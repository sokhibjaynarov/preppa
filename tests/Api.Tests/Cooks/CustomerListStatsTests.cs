using Microsoft.AspNetCore.Hosting;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Preppa.Api.Cooks;
using Preppa.Api.Tests.Customers;
using Preppa.Api.Tests.Impersonation;
using Preppa.Api.Tests.Seed;
using Preppa.Domain.Cooks;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;
using Preppa.Domain.Platform;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using static Preppa.Api.Tests.Deadlines.DeadlineWorld;

namespace Preppa.Api.Tests.Cooks;

/// <summary>
/// "Mijozlar" (design approved 2026-12-09): every row of the list and the customer card carry the default address's
/// name, how many orders the customer made (cancelled ones do not count) and the date of the latest one. One grouped
/// query each, never a query per customer; another cook's rows never count; an admin acting as the cook never sees a
/// personal address's name.
/// </summary>
public sealed class CustomerListStatsTests(ApiPostgresFixture fixture)
{
    private const string PersonalName = "sentinel-uy-nomi";

    private IServiceProvider Services => fixture.Services;

    [Fact]
    public async Task List_OrderCountAndLastOrderDate_SkipCancelledOrders()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(5));
        var (busy, _) = await OrderAsync(fixture, world, "Band"); // today's order through the customer API
        await AddOrderAsync(world, busy, today.AddDays(-3), OrderStatus.Delivered);
        await AddOrderAsync(world, busy, today.AddDays(-1), OrderStatus.Cancelled); // later, but cancelled: no
        var onlyCancelled = await CustomerApi.CustomerAsync(Services, world, firstName: "Bekor");
        await AddOrderAsync(world, onlyCancelled, today.AddDays(-2), OrderStatus.Cancelled);
        var past = await CustomerApi.CustomerAsync(Services, world, firstName: "Eski");
        await AddOrderAsync(world, past, today.AddDays(-5), OrderStatus.Delivered);
        await AddOrderAsync(world, past, today.AddDays(-4), OrderStatus.Delivered);
        var none = await CustomerApi.CustomerAsync(Services, world, firstName: "Yangi");
        using var cook = CookClient(fixture, world.Cook);

        var rows = await GetAsync<List<CookCustomerListItem>>(cook, "/api/cook/customers?sort=debt");

        Assert.Equal((2, today), Stats(rows, busy.ProfileId!.Value));
        Assert.Equal((0, null), Stats(rows, onlyCancelled.ProfileId!.Value));
        Assert.Equal((2, today.AddDays(-4)), Stats(rows, past.ProfileId!.Value));
        Assert.Equal((0, null), Stats(rows, none.ProfileId!.Value));
    }

    [Fact]
    public async Task Card_HasTheSameOrderCountAndLastOrderDate()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(5));
        var customer = await CustomerApi.CustomerAsync(Services, world, firstName: "Dilnoza");
        var id = customer.ProfileId!.Value;
        await AddOrderAsync(world, customer, today.AddDays(-7), OrderStatus.Delivered);
        await AddOrderAsync(world, customer, today.AddDays(-2), OrderStatus.Delivered);
        await AddOrderAsync(world, customer, today.AddDays(-1), OrderStatus.Cancelled);
        var fresh = await CustomerApi.CustomerAsync(Services, world, firstName: "Yangi");
        using var cook = CookClient(fixture, world.Cook);

        var card = await GetAsync<CustomerDebtDetail>(cook, $"/api/cook/customers/{id}/debt");
        var empty = await GetAsync<CustomerDebtDetail>(cook, $"/api/cook/customers/{fresh.ProfileId}/debt");

        Assert.Equal((2, today.AddDays(-2)), (card.OrderCount, card.LastOrderDate));
        Assert.Equal((0, null), (empty.OrderCount, empty.LastOrderDate));
    }

    /// <summary>
    /// An order is charged when its menu closes. Until then the list and the card say that it waits: with nothing unpaid the
    /// customer would look as if they had paid for it.
    /// </summary>
    [Fact]
    public async Task WaitingOrders_AreTheLiveOnesOfAMenuStillOpen_InTheListAndOnTheCard()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(5));
        var (customer, _) = await OrderAsync(fixture, world, "Kutmoqda"); // today's menu, which is open
        await AddOrderAsync(world, customer, today.AddDays(-3), OrderStatus.Delivered);
        var (changedTheirMind, orderId) = await OrderAsync(fixture, world, "Bekor");
        using var cook = CookClient(fixture, world.Cook);
        using (var cancel = await PostAsync(cook, $"/api/cook/orders/{orderId}/cancel", new { }))
        {
            cancel.EnsureSuccessStatusCode();
        }

        Assert.Equal((2, 1), await WaitingAsync(cook, customer));
        Assert.Equal((0, 0), await WaitingAsync(cook, changedTheirMind));

        await CloseMenuAsync(Services, world);

        Assert.Equal((2, 0), await WaitingAsync(cook, customer));
    }

    /// <summary>The orders and those of them that wait: the same in the list and on the card.</summary>
    private async Task<(int Orders, int Waiting)> WaitingAsync(HttpClient cook, SeededCustomer customer)
    {
        var id = customer.ProfileId!.Value;
        var row = Row(await GetAsync<List<CookCustomerListItem>>(cook, "/api/cook/customers?sort=debt"), id);
        var card = await GetAsync<CustomerDebtDetail>(cook, $"/api/cook/customers/{id}/debt");
        Assert.Equal((row.OrderCount, row.WaitingOrders), (card.OrderCount, card.WaitingOrders));
        return (row.OrderCount, row.WaitingOrders);
    }

    [Fact]
    public async Task AddressName_SharedActive_Inactive_Personal_AndNone()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var shared = await CustomerApi.CustomerAsync(Services, world, firstName: "Umumiy"); // default: the world's "IT Park"
        var none = await CustomerApi.CustomerAsync(Services, world, withAddress: false, firstName: "Manzilsiz");
        var inactive = await CustomerApi.CustomerAsync(Services, world, firstName: "Yopiq");
        await SetDefaultAddressAsync(inactive.ProfileId!.Value, world.InactiveAddressId);
        var personal = await CustomerApi.CustomerAsync(Services, world, withAddress: false, firstName: "Shaxsiy");
        await SetDefaultAddressAsync(personal.ProfileId!.Value, await PersonalAddressAsync(world, personal.ProfileId!.Value));
        using var cook = CookClient(fixture, world.Cook);

        var rows = await GetAsync<List<CookCustomerListItem>>(cook, "/api/cook/customers?sort=debt");

        Assert.Equal("IT Park", Row(rows, shared.ProfileId!.Value).AddressName);
        Assert.Null(Row(rows, none.ProfileId!.Value).AddressName);
        Assert.Null(Row(rows, inactive.ProfileId!.Value).AddressName); // a deactivated address is no address
        Assert.Equal(PersonalName, Row(rows, personal.ProfileId!.Value).AddressName);
        Assert.Equal("IT Park", (await GetAsync<CustomerDebtDetail>(cook, $"/api/cook/customers/{shared.ProfileId}/debt")).AddressName);
        Assert.Equal(PersonalName, (await GetAsync<CustomerDebtDetail>(cook, $"/api/cook/customers/{personal.ProfileId}/debt")).AddressName);
        Assert.Null((await GetAsync<CustomerDebtDetail>(cook, $"/api/cook/customers/{none.ProfileId}/debt")).AddressName);
    }

    [Theory]
    [InlineData(AdminRole.Owner)]
    [InlineData(AdminRole.Support)]
    public async Task AdminActingAsTheCook_NeverSeesAPersonalAddressName(AdminRole role)
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var shared = await CustomerApi.CustomerAsync(Services, world, firstName: "Umumiy");
        var personal = await CustomerApi.CustomerAsync(Services, world, withAddress: false, firstName: "Shaxsiy");
        await SetDefaultAddressAsync(personal.ProfileId!.Value, await PersonalAddressAsync(world, personal.ProfileId!.Value));
        var impersonation = ImpersonationApi.For(fixture);
        var session = await impersonation.SessionAsync(await impersonation.AdminAsync(role), world.Cook.CookId);

        var list = await impersonation.GetAsync(session.Token, "/api/cook/customers?sort=debt");
        var card = await impersonation.GetAsync(session.Token, $"/api/cook/customers/{personal.ProfileId}/debt");
        var sharedCard = await impersonation.GetAsync(session.Token, $"/api/cook/customers/{shared.ProfileId}/debt");

        Assert.DoesNotContain(PersonalName, list.Body, StringComparison.Ordinal);
        Assert.DoesNotContain(PersonalName, card.Body, StringComparison.Ordinal);
        Assert.Null(card.Json["addressName"]);
        Assert.Equal("IT Park", sharedCard.Json["addressName"]!.GetValue<string>()); // a shared address stays visible
        var row = list.Json.AsArray().Single(item => item!["id"]!.GetValue<long>() == personal.ProfileId)!;
        Assert.Null(row["addressName"]);
        var sharedRow = list.Json.AsArray().Single(item => item!["id"]!.GetValue<long>() == shared.ProfileId)!;
        Assert.Equal("IT Park", sharedRow["addressName"]!.GetValue<string>());
    }

    [Fact]
    public async Task AnotherCooksOrdersAndAddresses_AreNotCounted()
    {
        var a = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var b = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(5));
        var customerA = await CustomerApi.CustomerAsync(Services, a, firstName: "A mijoz");
        var customerB = await CustomerApi.CustomerAsync(Services, b, firstName: "B mijoz");
        await AddOrderAsync(a, customerA, today.AddDays(-1), OrderStatus.Delivered);
        await AddOrderAsync(b, customerB, today.AddDays(-1), OrderStatus.Delivered);
        await AddOrderAsync(b, customerB, today.AddDays(-2), OrderStatus.Delivered);
        using var cookA = CookClient(fixture, a.Cook);

        var rows = await GetAsync<List<CookCustomerListItem>>(cookA, "/api/cook/customers?sort=debt");

        Assert.Equal([customerA.ProfileId!.Value], rows.Select(row => row.Id));
        Assert.Equal((1, today.AddDays(-1)), Stats(rows, customerA.ProfileId!.Value));
        using var foreign = await cookA.GetAsync($"/api/cook/customers/{customerB.ProfileId}/debt", Ct);
        Assert.Equal(System.Net.HttpStatusCode.NotFound, foreign.StatusCode);
    }

    [Fact]
    public async Task List_RunsTheSameNumberOfQueries_ForOneCustomerAndForTwelve()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(5));
        var first = await CustomerApi.CustomerAsync(Services, world, firstName: "Birinchi");
        await AddOrderAsync(world, first, today.AddDays(-1), OrderStatus.Delivered);
        var logs = new CapturingLoggerProvider();
        await using var host = new ApiFactory(
            fixture.ConnectionString, null,
            builder => builder.ConfigureLogging(logging =>
            {
                logging.AddProvider(logs);
                logging.AddFilter<CapturingLoggerProvider>("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.Information);
            }));
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", CustomerApi.CookToken(host.Services, world.Cook));

        await client.GetAsync("/api/cook/customers?sort=debt", Ct); // warm-up (first request builds the model)
        var before = logs.Entries.Count(IsSql);
        (await client.GetAsync("/api/cook/customers?sort=debt", Ct)).EnsureSuccessStatusCode();
        var queriesForOne = logs.Entries.Count(IsSql) - before;

        for (var i = 0; i < 11; i++)
        {
            var customer = await CustomerApi.CustomerAsync(Services, world, firstName: $"Mijoz {i}");
            await AddOrderAsync(world, customer, today.AddDays(-1 - i), OrderStatus.Delivered);
        }

        before = logs.Entries.Count(IsSql);
        var rows = await client.GetFromJsonAsync<List<CookCustomerListItem>>("/api/cook/customers?sort=debt", CustomerApi.Json(Services), Ct);
        var queriesForTwelve = logs.Entries.Count(IsSql) - before;

        Assert.Equal(12, rows!.Count);
        Assert.True(queriesForOne > 0, "no SQL was captured");
        Assert.Equal(queriesForOne, queriesForTwelve);
    }

    private static bool IsSql(string entry) => entry.Contains("Microsoft.EntityFrameworkCore.Database.Command", StringComparison.Ordinal) && entry.Contains("Executed DbCommand", StringComparison.Ordinal);

    private static (int Orders, DateOnly? Last) Stats(List<CookCustomerListItem> rows, long id)
    {
        var row = Row(rows, id);
        return (row.OrderCount, row.LastOrderDate);
    }

    private static CookCustomerListItem Row(List<CookCustomerListItem> rows, long id) => rows.Single(row => row.Id == id);

    private async Task<T> GetAsync<T>(HttpClient client, string path) => await CustomerApi.GetAsync<T>(Services, client, path);

    /// <summary>An order on its own menu (a closed menu of that day), as <see cref="OrderAsync"/> leaves none behind.</summary>
    private async Task AddOrderAsync(CustomerWorld world, SeededCustomer customer, DateOnly date, OrderStatus status)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        var menu = await db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name])
            .FirstOrDefaultAsync(row => row.CookId == world.Cook.CookId && row.Date == date, Ct);
        if (menu is null)
        {
            menu = new DailyMenu { CookId = world.Cook.CookId, Date = date, DeadlineAt = DateTimeOffset.UtcNow.AddDays(-1), Status = MenuStatus.Closed };
            db.DailyMenus.Add(menu);
            await db.SaveChangesAsync(Ct);
        }

        db.Orders.Add(new Order
        {
            CookId = world.Cook.CookId, MenuId = menu.Id, CookCustomerId = customer.ProfileId!.Value, CreatedBy = customer.UserId, AddressId = world.AddressId, Status = status,
            Subtotal = 35_000, Total = 35_000, ClientRequestId = Guid.NewGuid(),
        });
        await db.SaveChangesAsync(Ct);
    }

    private async Task SetDefaultAddressAsync(long profileId, long addressId)
    {
        await using var scope = Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<PreppaDbContext>().CookCustomers.IgnoreQueryFilters([TenantFilter.Name])
            .Where(profile => profile.Id == profileId).ExecuteUpdateAsync(set => set.SetProperty(profile => profile.DefaultAddressId, addressId), Ct);
    }

    private async Task<long> PersonalAddressAsync(CustomerWorld world, long profileId)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        var address = new Address
        {
            CookId = world.Cook.CookId, Kind = AddressKind.Personal, CookCustomerId = profileId, Name = PersonalName, Lat = 41.2995, Lng = 69.2401,
            AddressText = "Chilonzor 9",
        };
        db.Addresses.Add(address);
        await db.SaveChangesAsync(Ct);
        return address.Id;
    }
}
