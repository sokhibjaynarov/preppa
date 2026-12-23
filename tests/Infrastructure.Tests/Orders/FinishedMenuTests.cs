using Microsoft.EntityFrameworkCore;
using Preppa.Domain;
using Preppa.Domain.Finance;
using Preppa.Domain.Orders;
using Preppa.Infrastructure.Audit;
using Preppa.Infrastructure.Orders;

namespace Preppa.Infrastructure.Tests.Orders;

/// <summary>
/// How long a closed menu stays editable for the cook (SPEC "Qoidalar"): orders are added until the end of the Tashkent
/// day after the menu's, changed and cancelled for seven days. Money for them is recorded at any time.
/// </summary>
public sealed class FinishedMenuTests(PostgresFixture fixture)
{
    private readonly TestClock _clock = new(OrderSeed.Now);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DateTimeOffset Tashkent(int day, int hour, int minute) => TashkentTime.At(new DateOnly(2026, 12, day), new TimeOnly(hour, minute));

    [Fact]
    public async Task LateOrder_UntilTheEndOfTheNextDay()
    {
        var (seed, _) = await ClosedMenuAsync(customers: 3);

        _clock.Now = Tashkent(4, 23, 59);
        Assert.Null((await AddAsync(seed, seed.Customers[1])).Error);

        _clock.Now = Tashkent(5, 0, 0);
        Assert.Equal(OrderError.MenuFinished, (await AddAsync(seed, seed.Customers[2])).Error);

        await using var db = fixture.CreateContext(seed.CookId);
        Assert.False(await db.Orders.AnyAsync(order => order.CookCustomerId == seed.Customers[2], Ct));
        Assert.Equal(2, (await db.DailyMenuItems.SingleAsync(item => item.Id == seed.SaladItemId, Ct)).SoldCount);
    }

    [Fact]
    public async Task ARepeatedLateOrder_IsStillTheSameOrder_WhenTheMenuFinishedMeanwhile()
    {
        var (seed, _) = await ClosedMenuAsync(customers: 2);
        var requestId = Guid.NewGuid();
        _clock.Now = Tashkent(4, 23, 59);
        var placed = await AddAsync(seed, seed.Customers[1], requestId);

        _clock.Now = Tashkent(5, 0, 1);
        var repeated = await AddAsync(seed, seed.Customers[1], requestId);

        Assert.Null(repeated.Error);
        Assert.Equal((placed.Order!.Id, false), (repeated.Order!.Id, repeated.Created));
    }

    [Fact]
    public async Task ChangeAndCancel_ForSevenDays_ThenTheLedgerStaysAsItIs()
    {
        var (seed, order) = await ClosedMenuAsync();

        _clock.Now = Tashkent(10, 23, 59);
        Assert.Null((await ChangeAsync(seed, order, qty: 2)).Error);

        _clock.Now = Tashkent(11, 0, 0);
        Assert.Equal(OrderError.MenuFinished, (await ChangeAsync(seed, order, qty: 3)).Error);
        Assert.Equal(OrderError.MenuFinished, (await CancelAsync(seed, order)).Error);

        await using var db = fixture.CreateContext(seed.CookId);
        Assert.Equal((2 * 12_000L) + 5_000, (await CustomerDebt.ComputeAsync(db, seed.Customers[0], Ct)).Total);
        Assert.Equal(OrderStatus.Preparing, (await db.Orders.SingleAsync(row => row.Id == order, Ct)).Status);
    }

    [Fact]
    public async Task ARepeatedCancel_StaysACancel_AndMoneyIsRecordedAtAnyTime()
    {
        var (seed, order) = await ClosedMenuAsync();
        var (paidSeed, paidOrder) = await ClosedMenuAsync();
        Assert.Null((await CancelAsync(seed, order)).Error);

        _clock.Now = Tashkent(30, 12, 0);

        Assert.Equal((null, OrderStatus.Cancelled), await AgainAsync());
        await using var db = fixture.CreateContext(paidSeed.CookId);
        var paid = await new OrderPayments(db, _clock).MarkOrderPaidAsync(paidOrder, PaymentMethod.Cash, AuditActor.Cook(paidSeed.OwnerUserId), Ct);
        Assert.Equal([paidOrder], paid.PaidOrderIds);

        async Task<(OrderError?, OrderStatus)> AgainAsync()
        {
            var again = await CancelAsync(seed, order);
            return (again.Error, again.Order!.Status);
        }
    }

    /// <summary>A menu of 2026-12-03 closed at its deadline, with one order: a salad for the first customer.</summary>
    private async Task<(OrderSeed Seed, long Order)> ClosedMenuAsync(int customers = 1)
    {
        _clock.Now = OrderSeed.Now;
        var seed = await OrderSeed.CreateAsync(fixture, Ct, customers: customers);
        var order = await DebtSeed.PlaceAsync(
            fixture, seed, _clock, seed.MenuId, seed.Customers[0], [new OrderLine(seed.SaladItemId, 1)], OrderPaymentMethod.Cash, Ct);
        _clock.Now = seed.DeadlineAt.AddSeconds(1);
        await DebtSeed.CloseDueAsync(fixture, seed, _clock, Ct);
        return (seed, order.Id);
    }

    private async Task<OrderResult> AddAsync(OrderSeed seed, long customer, Guid? requestId = null)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        return await new OrderPlacement(db, _clock).PlaceAsync(
            new PlaceOrderRequest(
                requestId ?? Guid.NewGuid(), seed.MenuId, customer, seed.AddressId, [new OrderLine(seed.SaladItemId, 1)],
                OrderPaymentMethod.Cash, null, seed.OwnerUserId)
            {
                AllowClosedMenu = true,
            },
            Ct);
    }

    private async Task<OrderResult> ChangeAsync(OrderSeed seed, long order, int qty)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        return await new OrderChanges(db, _clock).ChangeAsync(
            order, new ChangeOrderRequest(seed.AddressId, [new OrderLine(seed.SaladItemId, qty)], OrderPaymentMethod.Cash, null), Ct,
            allowClosedMenu: true, actorUserId: seed.OwnerUserId);
    }

    private async Task<OrderResult> CancelAsync(OrderSeed seed, long order)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        return await new OrderCancellation(db, _clock).CancelAsync(order, Ct, allowClosedMenu: true, actorUserId: seed.OwnerUserId);
    }
}
