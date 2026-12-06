using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Bonuses;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using static Oshpazim.Api.Tests.Owner.StatsSeed;

namespace Oshpazim.Api.Tests.Owner;

/// <summary>
/// Step 14, Task 7: the cook card's "Manzillar" tab. Last 30 days by menu date; shared addresses with orders, menus and
/// bonus hits; personal addresses only as two numbers.
/// </summary>
public sealed class AdminCookAddressTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    private async Task<JsonElement> GetAsync(long cookId, AdminRole role = AdminRole.Support)
    {
        using var client = fixture.CreateClient(await AdminTokenAsync(Services, role));
        using var response = await client.GetAsync($"/api/admin/cooks/{cookId}/addresses", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct)).RootElement.Clone();
    }

    private static JsonElement Shared(JsonElement body, string name) =>
        body.GetProperty("shared").EnumerateArray().Single(row => row.GetProperty("name").GetString() == name);

    private Task HitBonusAsync(long cookId, long menuId, string addressName) =>
        WithDbAsync(Services, async db =>
        {
            var addressId = await db.Addresses.IgnoreQueryFilters([TenantFilter.Name])
                .Where(a => a.CookId == cookId && a.Name == addressName).Select(a => a.Id).SingleAsync(Ct);
            var rule = new BonusRule { CookId = cookId, AddressId = addressId, Type = BonusType.FreeDelivery, Threshold = 2 };
            db.BonusRules.Add(rule);
            await db.SaveChangesAsync(Ct);
            db.BonusApplications.Add(new BonusApplication { CookId = cookId, RuleId = rule.Id, MenuId = menuId, AddressId = addressId, Amount = 0 });
            await db.SaveChangesAsync(Ct);
        });

    [Fact]
    public async Task Shared_CountsOrdersAndBonusHits()
    {
        var cook = await CookAsync(Services, status: CookStatus.Active);
        var first = await MenuAsync(Services, cook.CookId, Today.AddDays(-1), MenuStatus.Closed,
            new SeedOrder("IT Park", 30_000), new SeedOrder("IT Park", 30_000), new SeedOrder("Bank", 30_000));
        await MenuAsync(Services, cook.CookId, Today.AddDays(-2), MenuStatus.Closed, new SeedOrder("IT Park", 30_000));
        await HitBonusAsync(cook.CookId, first, "IT Park");

        var body = await GetAsync(cook.CookId);

        Assert.Equal(30, body.GetProperty("days").GetInt32());
        var itPark = Shared(body, "IT Park");
        Assert.Equal(3, itPark.GetProperty("orders").GetInt64());
        Assert.Equal(2, itPark.GetProperty("menus").GetInt64());
        Assert.Equal(1, itPark.GetProperty("bonusReached").GetInt64());
        Assert.Equal(0.5, itPark.GetProperty("bonusShare").GetDouble());
        var bank = Shared(body, "Bank");
        Assert.Equal(1, bank.GetProperty("orders").GetInt64());
        Assert.Equal(0, bank.GetProperty("bonusShare").GetDouble());
    }

    [Fact]
    public async Task Cancelled_NotCounted()
    {
        var cook = await CookAsync(Services, status: CookStatus.Active);
        await MenuAsync(Services, cook.CookId, Today.AddDays(-1), MenuStatus.Closed,
            new SeedOrder("IT Park", 30_000), new SeedOrder("IT Park", 30_000, Cancelled: true), new SeedOrder("Bank", 30_000, Cancelled: true));

        var body = await GetAsync(cook.CookId);

        Assert.Equal(1, Shared(body, "IT Park").GetProperty("orders").GetInt64());
        var bank = Shared(body, "Bank");
        Assert.Equal(0, bank.GetProperty("orders").GetInt64());
        Assert.Equal(0, bank.GetProperty("menus").GetInt64());
    }

    [Fact]
    public async Task MenuOlderThan30Days_NotCounted()
    {
        var cook = await CookAsync(Services, status: CookStatus.Active);
        await MenuAsync(Services, cook.CookId, Today.AddDays(-29), MenuStatus.Closed, new SeedOrder("IT Park", 30_000));
        await MenuAsync(Services, cook.CookId, Today.AddDays(-30), MenuStatus.Closed, new SeedOrder("IT Park", 30_000));

        var body = await GetAsync(cook.CookId);

        var row = Shared(body, "IT Park");
        Assert.Equal(1, row.GetProperty("orders").GetInt64());
        Assert.Equal(1, row.GetProperty("menus").GetInt64());
    }

    [Fact]
    public async Task Personal_OnlyCounts()
    {
        var cook = await CookAsync(Services, status: CookStatus.Active);
        await MenuAsync(Services, cook.CookId, Today.AddDays(-1), MenuStatus.Closed,
            new SeedOrder("IT Park", 30_000), new SeedOrder("sentinel-addr-q7", 30_000, Personal: true), new SeedOrder("sentinel-addr-q7b", 30_000, Personal: true));

        using var client = fixture.CreateClient(await AdminTokenAsync(Services, AdminRole.Owner));
        using var response = await client.GetAsync($"/api/admin/cooks/{cook.CookId}/addresses", Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        var body = JsonDocument.Parse(text).RootElement;

        Assert.DoesNotContain("sentinel-addr-q7", text, StringComparison.Ordinal);
        Assert.DoesNotContain("41.2875", text, StringComparison.Ordinal);
        Assert.Equal(2, body.GetProperty("personalCount").GetInt64());
        Assert.Equal(2, body.GetProperty("personalOrders").GetInt64());
        Assert.Single(body.GetProperty("shared").EnumerateArray());
    }

    [Fact]
    public async Task Support_SeesMaskedContactPhone_OwnerSeesWhole()
    {
        var cook = await CookAsync(Services, status: CookStatus.Active);
        await MenuAsync(Services, cook.CookId, Today.AddDays(-1), MenuStatus.Closed, new SeedOrder("IT Park", 30_000));
        await WithDbAsync(Services, db => db.Addresses.IgnoreQueryFilters([TenantFilter.Name])
            .Where(a => a.CookId == cook.CookId)
            .ExecuteUpdateAsync(set => set
                .SetProperty(a => a.ContactName, "Aziza")
                .SetProperty(a => a.ContactPhone, "+998901234512")
                .SetProperty(a => a.Active, false), Ct));

        var support = Shared(await GetAsync(cook.CookId, AdminRole.Support), "IT Park");
        var owner = Shared(await GetAsync(cook.CookId, AdminRole.Owner), "IT Park");

        Assert.Equal("+998 90 *** ** 12", support.GetProperty("contactPhone").GetString());
        Assert.Equal("+998901234512", owner.GetProperty("contactPhone").GetString());
        Assert.Equal("Aziza", support.GetProperty("contactName").GetString());
        Assert.False(support.GetProperty("active").GetBoolean());
    }

    [Fact]
    public async Task UnknownCook_Is404()
    {
        using var client = fixture.CreateClient(await AdminTokenAsync(Services, AdminRole.Support));
        using var response = await client.GetAsync("/api/admin/cooks/999999999/addresses", Ct);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
