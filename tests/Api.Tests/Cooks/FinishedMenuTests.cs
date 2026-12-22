using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Cooks;
using Preppa.Api.Tests.Customers;
using Preppa.Api.Tests.Impersonation;
using Preppa.Domain;
using Preppa.Domain.Orders;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence.Tenancy;
using static Preppa.Api.Tests.Deadlines.DeadlineWorld;

namespace Preppa.Api.Tests.Cooks;

/// <summary>
/// A closed menu ends for the cook (SPEC "Qoidalar"): orders are added until the end of the next Tashkent day, changed and
/// cancelled for seven days, then 409 <c>menu_finished</c>. The panel gets the same answer beforehand
/// (<c>canAddOrder</c>, <c>canChange</c>), money is recorded at any time, and an admin acting as the cook has no other rule.
/// </summary>
public sealed class FinishedMenuTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    [Fact]
    public async Task TheDayAfter_TheCookStillAddsAnOrder()
    {
        var (world, orderId) = await ClosedMenuAsync(daysAgo: 1);
        using var cook = CookClient(fixture, world.Cook);

        var orders = await OrdersAsync(cook, world);
        Assert.True(orders.CanAddOrder);
        Assert.True(orders.Orders.Single(order => order.Id == orderId).CanChange);

        using var added = await AddAsync(cook, world);
        Assert.Equal(HttpStatusCode.Created, added.StatusCode);
    }

    [Fact]
    public async Task FromTheSecondDay_NoNewOrder_ButAnOrderStillChanges()
    {
        var (world, orderId) = await ClosedMenuAsync(daysAgo: 2);
        using var cook = CookClient(fixture, world.Cook);

        var orders = await OrdersAsync(cook, world);
        Assert.False(orders.CanAddOrder);
        Assert.True(orders.Orders.Single(order => order.Id == orderId).CanChange);

        using (var added = await AddAsync(cook, world))
        {
            await CustomerApi.AssertProblemAsync(added, HttpStatusCode.Conflict, "menu_finished");
        }

        using var changed = await ChangeAsync(cook, world, orderId, qty: 2);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(65_000, (await CustomerApi.ReadAsync<PlacedOrderResponse>(Services, changed)).Order.Total);
    }

    [Fact]
    public async Task AfterSevenDays_NoChangeAndNoCancel_ButTheOrderIsStillPaid()
    {
        var (world, orderId) = await ClosedMenuAsync(daysAgo: 7);
        using var cook = CookClient(fixture, world.Cook);
        using (var last = await ChangeAsync(cook, world, orderId, qty: 2))
        {
            Assert.Equal(HttpStatusCode.OK, last.StatusCode);
        }

        await MoveMenuAsync(world, daysAgo: 8);

        Assert.False((await OrdersAsync(cook, world)).Orders.Single(order => order.Id == orderId).CanChange);
        using (var changed = await ChangeAsync(cook, world, orderId, qty: 3))
        {
            await CustomerApi.AssertProblemAsync(changed, HttpStatusCode.Conflict, "menu_finished");
        }

        using (var cancelled = await PostAsync(cook, $"/api/cook/orders/{orderId}/cancel", new { }))
        {
            await CustomerApi.AssertProblemAsync(cancelled, HttpStatusCode.Conflict, "menu_finished");
        }

        using var paid = await PostAsync(cook, $"/api/cook/orders/{orderId}/payment", new { method = "cash" });
        var order = await CustomerApi.ReadAsync<CookOrderDetail>(Services, paid);
        Assert.Equal((65_000L, 65_000L, PaidStatus.Paid, false), (order.Total, order.Paid, order.PaidStatus, order.CanChange));
    }

    [Fact]
    public async Task AnAdminActingAsTheCook_FollowsTheSameRule()
    {
        var (world, orderId) = await ClosedMenuAsync(daysAgo: 8);
        var api = ImpersonationApi.For(fixture);
        var session = await api.SessionAsync(await api.AdminAsync(AdminRole.Owner), world.Cook.CookId, write: true);
        using var admin = fixture.CreateClient(session.Token);

        using var added = await AddAsync(admin, world);
        using var changed = await ChangeAsync(admin, world, orderId, qty: 2);
        using var cancelled = await PostAsync(admin, $"/api/cook/orders/{orderId}/cancel", new { });

        Assert.All([added, changed, cancelled], response => Assert.Equal(HttpStatusCode.Conflict, response.StatusCode));
        await CustomerApi.AssertProblemAsync(cancelled, HttpStatusCode.Conflict, "menu_finished");
    }

    /// <summary>What the panel offers follows the order's own state too: a delivered one is final, a cancelled one is over.</summary>
    [Fact]
    public async Task OpenMenu_OffersBoth_ExceptForACancelledOrder()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var (_, orderId) = await OrderAsync(fixture, world, "Dilnoza");
        using var cook = CookClient(fixture, world.Cook);

        var open = await OrdersAsync(cook, world);
        Assert.Equal((true, true), (open.CanAddOrder, open.Orders.Single().CanChange));

        using (var cancelled = await PostAsync(cook, $"/api/cook/orders/{orderId}/cancel", new { }))
        {
            Assert.False((await CustomerApi.ReadAsync<PlacedOrderResponse>(Services, cancelled)).Order.CanChange);
        }
    }

    /// <summary>A menu with one order (a plov, 35 000 with delivery), closed, and then moved to an earlier day.</summary>
    private async Task<(CustomerWorld World, long OrderId)> ClosedMenuAsync(int daysAgo)
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var (_, orderId) = await OrderAsync(fixture, world, "Dilnoza");
        await CloseMenuAsync(Services, world);
        await MoveMenuAsync(world, daysAgo);
        return (world, orderId);
    }

    private Task<int> MoveMenuAsync(CustomerWorld world, int daysAgo)
    {
        var now = DateTimeOffset.UtcNow;
        var day = TashkentTime.Today(now).AddDays(-daysAgo);
        return WithDbAsync(Services, db => db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name])
            .Where(menu => menu.Id == world.MenuId)
            .ExecuteUpdateAsync(
                set => set.SetProperty(menu => menu.Date, day).SetProperty(menu => menu.DeadlineAt, now.AddDays(-daysAgo).AddSeconds(-1)), Ct));
    }

    private Task<MenuOrdersResponse> OrdersAsync(HttpClient cook, CustomerWorld world) =>
        CustomerApi.GetAsync<MenuOrdersResponse>(Services, cook, $"/api/cook/menus/{world.MenuId}/orders");

    private async Task<HttpResponseMessage> AddAsync(HttpClient cook, CustomerWorld world)
    {
        var customer = await CustomerApi.CustomerAsync(Services, world, firstName: "Sardor");
        return await PostAsync(cook, $"/api/cook/menus/{world.MenuId}/orders", new
        {
            clientRequestId = Guid.NewGuid(),
            cookCustomerId = customer.ProfileId,
            addressId = world.AddressId,
            items = new[] { new { menuItemId = world.SaladItemId, qty = 1 } },
            paymentMethod = "cash",
        });
    }

    private static Task<HttpResponseMessage> ChangeAsync(HttpClient cook, CustomerWorld world, long orderId, int qty) =>
        cook.PutAsJsonAsync($"/api/cook/orders/{orderId}", new
        {
            addressId = world.AddressId,
            items = new[] { new { menuItemId = world.PlovItemId, qty } },
            paymentMethod = "cash",
        }, Ct);
}
