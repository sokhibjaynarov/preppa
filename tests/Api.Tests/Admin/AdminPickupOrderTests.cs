using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Api.Tests.Owner;
using static Preppa.Api.Tests.Owner.StatsSeed;

namespace Preppa.Api.Tests.Admin;

/// <summary>"Buyurtmalar": a pickup order is not a shared address, and has its own address type in the filter.</summary>
public sealed class AdminPickupOrderTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    [Fact]
    public async Task PickupOrder_HasItsOwnAddressKind_AndFilter()
    {
        var cook = await CookAsync(Services, "Olib ketishli");
        var day = Today.AddDays(-25);
        var menuId = await MenuAsync(Services, cook.CookId, day, MenuStatus.Closed,
            new SeedOrder("IT Park", 10_000), new SeedOrder("Bank", 20_000));
        await WithDbAsync(Services, async db =>
        {
            var order = await db.Orders.IgnoreQueryFilters([TenantFilter.Name]).Where(row => row.MenuId == menuId)
                .OrderByDescending(row => row.Id).FirstAsync(Ct);
            (order.Fulfillment, order.AddressId) = (OrderFulfillment.Pickup, null);
            await db.SaveChangesAsync(Ct);
        });
        using var owner = fixture.CreateClient(await AdminTokenAsync(Services, AdminRole.Owner));
        var date = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var url = $"/api/admin/orders?from={date}&to={date}&cookId={cook.CookId}";

        var pickup = (await owner.GetFromJsonAsync<JsonObject>(url + "&addressKind=pickup", Ct))!;
        var shared = (await owner.GetFromJsonAsync<JsonObject>(url + "&addressKind=shared", Ct))!;

        Assert.Equal(1, pickup["total"]!.GetValue<int>());
        Assert.Equal("pickup", pickup["items"]![0]!["addressKind"]!.GetValue<string>());
        Assert.Null(pickup["items"]![0]!["addressName"]);
        Assert.Equal(1, shared["total"]!.GetValue<int>());
        Assert.Equal("shared", shared["items"]![0]!["addressKind"]!.GetValue<string>());
    }
}
