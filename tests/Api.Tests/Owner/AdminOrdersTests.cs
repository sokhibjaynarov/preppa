using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Domain;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Orders;
using Oshpazim.Domain.Platform;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using static Oshpazim.Api.Tests.Owner.StatsSeed;

namespace Oshpazim.Api.Tests.Owner;

/// <summary>Step 14, Task 10: the platform-wide orders list ("Buyurtmalar").</summary>
public sealed class AdminOrdersTests(ApiPostgresFixture fixture)
{
    private static readonly string[] Filters = [TenantFilter.Name];

    private IServiceProvider Services => fixture.Services;

    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static async Task<JsonObject> GetAsync(HttpClient client, string url) =>
        (await client.GetFromJsonAsync<JsonObject>(url, Ct))!;

    private async Task<HttpClient> OwnerAsync() => fixture.CreateClient(await AdminTokenAsync(Services, AdminRole.Owner));

    private static async Task<HttpStatusCode> StatusOfAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url, Ct);
        return response.StatusCode;
    }

    /// <summary>The default range (the last 7 days) follows the injected clock, not the machine's.</summary>
    [Fact]
    public async Task Orders_DefaultRange_FollowsTheClock()
    {
        var clock = new ManualTimeProvider(DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.AddDays(30).ToUnixTimeSeconds()));
        await using var factory = new ApiFactory(fixture.ConnectionString, null, builder => builder.ConfigureTestServices(
            services => services.AddSingleton<TimeProvider>(clock)));
        var cook = await CookAsync(factory.Services, "Soatli buyurtmali");
        var clockToday = TashkentTime.Today(clock.GetUtcNow());
        await MenuAsync(factory.Services, cook.CookId, clockToday.AddDays(-1), MenuStatus.Closed, new SeedOrder("IT Park", 12_345));
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", await AdminTokenAsync(Services, AdminRole.Owner));

        var page = await GetAsync(client, $"/api/admin/orders?cookId={cook.CookId}");

        Assert.Equal(1, page["total"]!.GetValue<int>());
    }

    [Fact]
    public async Task Orders_AcrossCooks_FilteredByMenuDate()
    {
        var first = await CookAsync(Services, "Birinchi buyurtmali");
        var second = await CookAsync(Services, "Ikkinchi buyurtmali");
        var day = Today.AddDays(-40);
        await MenuAsync(Services, first.CookId, day, MenuStatus.Closed, new SeedOrder("IT Park", 30_000), new SeedOrder("IT Park", 50_000));
        await MenuAsync(Services, second.CookId, day, MenuStatus.Closed, new SeedOrder("Bank", 20_000));
        await MenuAsync(Services, second.CookId, day.AddDays(-3), MenuStatus.Closed, new SeedOrder("Bank", 99_000));

        using var client = await OwnerAsync();
        var range = $"from={Iso(day.AddDays(-1))}&to={Iso(day)}";

        var one = await GetAsync(client, $"/api/admin/orders?{range}&cookId={first.CookId}");
        Assert.Equal(2, one["total"]!.GetValue<int>());
        Assert.Equal(80_000, one["sum"]!.GetValue<long>());
        var item = one["items"]![0]!;
        Assert.Equal("Birinchi buyurtmali", item["cookName"]!.GetValue<string>());
        Assert.Equal(Iso(day), item["menuDate"]!.GetValue<string>());
        Assert.Equal("shared", item["addressKind"]!.GetValue<string>());
        Assert.Equal("IT Park", item["addressName"]!.GetValue<string>());
        Assert.Equal("Mijoz", item["customerName"]!.GetValue<string>());
        Assert.Equal("cash", item["paymentMethod"]!.GetValue<string>());
        Assert.Equal("unpaid", item["paidStatus"]!.GetValue<string>());
        Assert.Equal("preparing", item["status"]!.GetValue<string>());

        // The date, not the cook, decides: the second cook's older menu appears only in a wider range.
        var wide = await GetAsync(client, $"/api/admin/orders?from={Iso(day.AddDays(-5))}&to={Iso(day)}&cookId={second.CookId}");
        Assert.Equal(2, wide["total"]!.GetValue<int>());
        var narrow = await GetAsync(client, $"/api/admin/orders?{range}&cookId={second.CookId}");
        Assert.Equal(1, narrow["total"]!.GetValue<int>());

        var both = await GetAsync(client, $"/api/admin/orders?{range}");
        var cookIds = both["items"]!.AsArray().Select(row => row!["cookId"]!.GetValue<long>()).ToHashSet();
        Assert.Contains(first.CookId, cookIds);
        Assert.Contains(second.CookId, cookIds);
    }

    [Fact]
    public async Task Orders_FiltersAndSum()
    {
        var cook = await CookAsync(Services, "Filtrli buyurtmali");
        var day = Today.AddDays(-30);
        var menuId = await MenuAsync(Services, cook.CookId, day, MenuStatus.Closed,
            new SeedOrder("IT Park", 10_000), new SeedOrder("Bank", 20_000), new SeedOrder("Bank", 40_000, Cancelled: true), new SeedOrder("Uy", 5_000, Personal: true));
        await WithDbAsync(Services, async db =>
        {
            var orders = await db.Orders.IgnoreQueryFilters(Filters).Where(row => row.MenuId == menuId).OrderBy(row => row.Id).ToListAsync(Ct);
            orders[0].Status = OrderStatus.OnTheWay;
            orders[1].Status = OrderStatus.Delivered;
            orders[1].PaidStatus = PaidStatus.Paid;
            orders[1].PaymentMethod = OrderPaymentMethod.Credit;
            await db.SaveChangesAsync(Ct);
        });

        using var client = await OwnerAsync();
        var baseUrl = $"/api/admin/orders?from={Iso(day)}&to={Iso(day)}&cookId={cook.CookId}";

        var all = await GetAsync(client, baseUrl);
        Assert.Equal(4, all["total"]!.GetValue<int>());
        Assert.Equal(35_000, all["sum"]!.GetValue<long>());

        var onTheWay = await GetAsync(client, baseUrl + "&status=on_the_way");
        Assert.Equal(1, onTheWay["total"]!.GetValue<int>());
        Assert.Equal("on_the_way", onTheWay["items"]![0]!["status"]!.GetValue<string>());

        var delivered = await GetAsync(client, baseUrl + "&status=delivered&paid=paid");
        Assert.Equal(1, delivered["total"]!.GetValue<int>());
        Assert.Equal("credit", delivered["items"]![0]!["paymentMethod"]!.GetValue<string>());
        Assert.Equal("paid", delivered["items"]![0]!["paidStatus"]!.GetValue<string>());

        var cancelled = await GetAsync(client, baseUrl + "&status=cancelled");
        Assert.Equal(1, cancelled["total"]!.GetValue<int>());
        Assert.Equal(0, cancelled["sum"]!.GetValue<long>());

        Assert.Equal(3, (await GetAsync(client, baseUrl + "&paid=unpaid"))["total"]!.GetValue<int>());
        Assert.Equal(1, (await GetAsync(client, baseUrl + "&addressKind=personal"))["total"]!.GetValue<int>());
        Assert.Equal(3, (await GetAsync(client, baseUrl + "&addressKind=shared"))["total"]!.GetValue<int>());

        foreach (var bad in new[] { "status=wizard", "paid=maybe", "addressKind=home" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, await StatusOfAsync(client, $"{baseUrl}&{bad}"));
        }
    }

    [Fact]
    public async Task Orders_PersonalAddress_HasNoText()
    {
        var cook = await CookAsync(Services, "Shaxsiy manzilli");
        var day = Today.AddDays(-20);
        await MenuAsync(Services, cook.CookId, day, MenuStatus.Closed, new SeedOrder("sentinel-orders-personal", 12_000, Personal: true));

        using var client = await OwnerAsync();
        var body = await client.GetStringAsync($"/api/admin/orders?from={Iso(day)}&to={Iso(day)}&cookId={cook.CookId}", Ct);
        var item = JsonNode.Parse(body)!["items"]![0]!;

        Assert.Equal("personal", item["addressKind"]!.GetValue<string>());
        Assert.Null(item["addressName"]);
        Assert.DoesNotContain("sentinel-orders-personal", body, StringComparison.Ordinal);
        Assert.DoesNotContain("41.2875", body, StringComparison.Ordinal);
        Assert.DoesNotContain("69.2041", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Orders_NoCustomerPhone()
    {
        var cook = await CookAsync(Services, "Telefonsiz buyurtmali");
        var day = Today.AddDays(-21);
        await MenuAsync(Services, cook.CookId, day, MenuStatus.Closed, new SeedOrder("IT Park", 12_000));
        await WithDbAsync(Services, db => db.Users
            .Where(user => db.CookCustomers.IgnoreQueryFilters(Filters).Any(profile => profile.CookId == cook.CookId && profile.UserId == user.Id))
            .ExecuteUpdateAsync(set => set.SetProperty(user => user.Phone, "+998901234567"), Ct));

        using var client = await OwnerAsync();
        var body = await client.GetStringAsync($"/api/admin/orders?from={Iso(day)}&to={Iso(day)}&cookId={cook.CookId}", Ct);

        Assert.Contains("customerName", body, StringComparison.Ordinal);
        Assert.DoesNotContain("998901234567", body, StringComparison.Ordinal);
        Assert.DoesNotContain("90 123", body, StringComparison.Ordinal);
        Assert.DoesNotContain("phone", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Orders_RangeTooLong_400()
    {
        using var client = await OwnerAsync();
        var to = Today;

        Assert.Equal(HttpStatusCode.OK, await StatusOfAsync(client, $"/api/admin/orders?from={Iso(to.AddDays(-91))}&to={Iso(to)}"));
        Assert.Equal(HttpStatusCode.BadRequest, await StatusOfAsync(client, $"/api/admin/orders?from={Iso(to.AddDays(-92))}&to={Iso(to)}"));
        Assert.Equal(HttpStatusCode.BadRequest, await StatusOfAsync(client, $"/api/admin/orders?from={Iso(to)}&to={Iso(to.AddDays(-1))}"));
        Assert.Equal(HttpStatusCode.BadRequest, await StatusOfAsync(client, $"/api/admin/orders?from={Iso(to)}"));
        Assert.Equal(HttpStatusCode.BadRequest, await StatusOfAsync(client, $"/api/admin/orders?to={Iso(to)}"));
        Assert.Equal(HttpStatusCode.BadRequest, await StatusOfAsync(client, "/api/admin/orders?from=nope&to=2026-01-01"));
    }

    [Fact]
    public async Task Orders_ExtremeDates_NeverThrow()
    {
        using var client = await OwnerAsync();

        Assert.Equal(HttpStatusCode.BadRequest, await StatusOfAsync(client, "/api/admin/orders?from=0001-01-01&to=9999-12-31"));
        Assert.Equal(HttpStatusCode.OK, await StatusOfAsync(client, "/api/admin/orders?from=9999-12-31&to=9999-12-31"));
        Assert.Equal(HttpStatusCode.OK, await StatusOfAsync(client, "/api/admin/orders?from=0001-01-01&to=0001-01-01"));
        Assert.Equal(HttpStatusCode.BadRequest, await StatusOfAsync(client, "/api/admin/orders?page=0"));
        Assert.Equal(HttpStatusCode.OK, await StatusOfAsync(client, "/api/admin/orders?page=2147483647"));
    }

    [Fact]
    public async Task Orders_DefaultsToLastSevenDays()
    {
        var cook = await CookAsync(Services, "Standart davr");
        await MenuAsync(Services, cook.CookId, Today.AddDays(-6), MenuStatus.Closed, new SeedOrder("IT Park", 1_000));
        await MenuAsync(Services, cook.CookId, Today.AddDays(-7), MenuStatus.Closed, new SeedOrder("IT Park", 2_000));

        using var client = await OwnerAsync();
        var result = await GetAsync(client, $"/api/admin/orders?cookId={cook.CookId}");

        Assert.Equal(1, result["total"]!.GetValue<int>());
        Assert.Equal(1_000, result["sum"]!.GetValue<long>());
    }

    [Fact]
    public async Task Orders_SupportAllowed()
    {
        var cook = await CookAsync(Services, "Support ko'radi");
        await MenuAsync(Services, cook.CookId, Today.AddDays(-2), MenuStatus.Closed, new SeedOrder("IT Park", 7_000));

        using var support = fixture.CreateClient(await AdminTokenAsync(Services, AdminRole.Support));
        var result = await GetAsync(support, $"/api/admin/orders?cookId={cook.CookId}");
        Assert.Equal(1, result["total"]!.GetValue<int>());

        using var anonymous = fixture.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusOfAsync(anonymous, "/api/admin/orders"));
    }
}
