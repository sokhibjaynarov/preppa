using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Orders;
using Oshpazim.Domain.Platform;
using Oshpazim.Infrastructure.Courier;
using Oshpazim.Infrastructure.Orders;

namespace Oshpazim.Infrastructure.Tests.Courier;

/// <summary>Step 13 (SPEC "Kuryer" 4–5, decisions 8, 9): "Yo'lga chiqdim" and "Yetkazildi" through a link.</summary>
public sealed class CourierDeliveriesTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Depart_MovesOnlyTheLinksPreparingOrders_Once_AndStartsTheLink()
    {
        var world = await CourierSeed.CreateAsync(fixture, Ct);
        var scope = await world.LinkAsync(fixture, Ct, world.ItParkId);

        await using (var db = fixture.CreateContext(world.CookId))
        {
            var first = await new CourierDeliveries(db, world.Clock).DepartAsync(scope, null, Ct);
            Assert.Equal([world.Orders[0], world.Orders[1]], first.Changed.Select(order => order.OrderId).Order());
        }

        await using (var db = fixture.CreateContext(world.CookId))
        {
            var again = await new CourierDeliveries(db, world.Clock).DepartAsync(scope, null, Ct);
            Assert.Empty(again.Changed);
        }

        await using var check = fixture.CreateContext(world.CookId);
        var statuses = await check.Orders.ToDictionaryAsync(order => order.Id, order => order.Status, Ct);
        Assert.Equal(OrderStatus.OnTheWay, statuses[world.Orders[0]]);
        Assert.Equal(OrderStatus.OnTheWay, statuses[world.Orders[1]]);
        Assert.Equal(OrderStatus.Preparing, statuses[world.Orders[2]]);
        Assert.Equal(OrderStatus.Preparing, statuses[world.Orders[3]]);
        Assert.NotNull((await check.CourierLinks.SingleAsync(link => link.Id == scope.LinkId, Ct)).StartedAt);
        var audit = await check.AuditLog.SingleAsync(row => row.Action == "courier_departed" && row.CookId == world.CookId, Ct);
        Assert.Equal((AuditActorType.Courier, scope.LinkId, (long?)null), (audit.ActorType, audit.CourierLinkId, audit.ActorUserId));
    }

    [Fact]
    public async Task Deliver_OneOrder_ThenTheWholeAddress_SkipsCancelled_LedgerUntouched()
    {
        var world = await CourierSeed.CreateAsync(fixture, Ct);
        var scope = await world.LinkAsync(fixture, Ct, world.ItParkId, world.BankId);
        await using (var db = fixture.CreateContext(world.CookId))
        {
            Assert.Null((await new OrderService(db, world.Clock).CancelAsync(world.Orders[1], Ct, allowClosedMenu: true, actorUserId: world.Seed.OwnerUserId)).Error);
        }

        int ledgerBefore;
        await using (var db = fixture.CreateContext(world.CookId))
        {
            ledgerBefore = await db.LedgerEntries.CountAsync(Ct);
            var one = await new CourierDeliveries(db, world.Clock).DeliverAsync(scope, [world.Orders[2]], null, null, Ct);
            Assert.Equal([world.Orders[2]], one.Changed.Select(order => order.OrderId));
        }

        await using (var db = fixture.CreateContext(world.CookId))
        {
            var address = await new CourierDeliveries(db, world.Clock).DeliverAsync(scope, null, world.ItParkId, null, Ct);
            Assert.Equal([world.Orders[0]], address.Changed.Select(order => order.OrderId));
        }

        await using var check = fixture.CreateContext(world.CookId);
        var orders = await check.Orders.ToDictionaryAsync(order => order.Id, Ct);
        Assert.Equal(OrderStatus.Delivered, orders[world.Orders[0]].Status);
        Assert.Equal(world.Clock.Now, orders[world.Orders[0]].DeliveredAt);
        Assert.Equal(OrderStatus.Cancelled, orders[world.Orders[1]].Status);
        Assert.Equal(OrderStatus.Delivered, orders[world.Orders[2]].Status);
        Assert.Equal(ledgerBefore, await check.LedgerEntries.CountAsync(Ct));
    }

    [Fact]
    public async Task Deliver_OutsideTheLink_IsNotFound_AndChangesNothing()
    {
        var world = await CourierSeed.CreateAsync(fixture, Ct);
        var scope = await world.LinkAsync(fixture, Ct, world.ItParkId);
        await using var db = fixture.CreateContext(world.CookId);
        var deliveries = new CourierDeliveries(db, world.Clock);

        Assert.Equal(CourierDeliveryError.NotFound, (await deliveries.DeliverAsync(scope, [world.Orders[0], world.Orders[3]], null, null, Ct)).Error);
        Assert.Equal(CourierDeliveryError.NotFound, (await deliveries.DeliverAsync(scope, null, world.HomeId, null, Ct)).Error);
        Assert.Equal(CourierDeliveryError.NotFound, (await deliveries.DeliverAsync(scope, [], null, null, Ct)).Error);
        Assert.Equal(CourierDeliveryError.NotFound, (await deliveries.DeliverAsync(scope, [long.MaxValue], null, null, Ct)).Error);
        Assert.Equal(0, await db.Orders.CountAsync(order => order.Status == OrderStatus.Delivered, Ct));
    }

    [Fact]
    public async Task BeforeCommit_RunsInTheTransaction_WithTheChangedOrdersOnly()
    {
        var world = await CourierSeed.CreateAsync(fixture, Ct);
        var scope = await world.LinkAsync(fixture, Ct, world.ItParkId);
        await using var db = fixture.CreateContext(world.CookId);
        IReadOnlyList<CourierOrderChange>? seen = null;

        await Assert.ThrowsAsync<InvalidOperationException>(() => new CourierDeliveries(db, world.Clock).DepartAsync(scope, (changed, _) =>
        {
            seen = changed;
            throw new InvalidOperationException("rollback");
        }, Ct));

        Assert.Equal(2, seen!.Count);
        await using var check = fixture.CreateContext(world.CookId);
        Assert.Equal(0, await check.Orders.CountAsync(order => order.Status == OrderStatus.OnTheWay, Ct));
    }

    [Fact]
    public async Task Cook_CanStillCancelAnOrderOnTheWay_ButNotADeliveredOne()
    {
        var world = await CourierSeed.CreateAsync(fixture, Ct);
        var scope = await world.LinkAsync(fixture, Ct, world.ItParkId, world.BankId);
        await using (var db = fixture.CreateContext(world.CookId))
        {
            await new CourierDeliveries(db, world.Clock).DepartAsync(scope, null, Ct);
        }

        await using (var db = fixture.CreateContext(world.CookId))
        {
            await new CourierDeliveries(db, world.Clock).DeliverAsync(scope, [world.Orders[2]], null, null, Ct);
        }

        await using var cook = fixture.CreateContext(world.CookId);
        var service = new OrderService(cook, world.Clock);
        Assert.Null((await service.CancelAsync(world.Orders[0], Ct, allowClosedMenu: true, actorUserId: world.Seed.OwnerUserId)).Error);
        Assert.Equal(OrderError.OrderNotEditable, (await service.CancelAsync(world.Orders[2], Ct, allowClosedMenu: true, actorUserId: world.Seed.OwnerUserId)).Error);
        Assert.Equal(0, (await CustomerDebt.ComputeAsync(cook, world.Seed.Customers[0], null, Ct)).Total);
        Assert.True(await cook.LedgerEntries.AnyAsync(entry => entry.OrderId == world.Orders[0] && entry.Type == LedgerEntryType.Adjustment, Ct));
    }
}
