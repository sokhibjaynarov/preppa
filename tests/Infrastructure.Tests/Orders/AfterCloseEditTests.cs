using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Bonuses;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Orders;
using Oshpazim.Infrastructure.Orders;

namespace Oshpazim.Infrastructure.Tests.Orders;

/// <summary>
/// Step 10: the cook edits an order of a closed menu (SPEC "Qoidalar"): the ledger gets an adjustment of the difference
/// (old − new, debt sign), the old charge stays, bonuses are not recomputed (the order keeps its delivery fee and
/// discount), the address cannot change (decision 6), a paid order that grows is unpaid again (decision 7), the credit
/// limit only warns (decision 8).
/// </summary>
public sealed class AfterCloseEditTests(PostgresFixture fixture)
{
    private const long Salad = 12_000;
    private const long Fee = 5_000;

    private readonly TestClock _clock = new(OrderSeed.Now);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task MoreFood_AdjustmentForTheDifference_OldChargeUntouched()
    {
        var (seed, order) = await ClosedOrderAsync();

        var result = await EditAsync(seed, order, [new(seed.SaladItemId, 2), new(seed.PlovItemId, 1)]);

        Assert.Null(result.Error);
        Assert.True(result.AfterClose);
        Assert.Equal(Salad + Fee, result.PreviousTotal);
        await using var db = fixture.CreateContext(seed.CookId);
        var entries = await db.LedgerEntries.Where(entry => entry.OrderId == order).OrderBy(entry => entry.Id).ToListAsync(Ct);
        Assert.Equal(
            [(LedgerEntryType.OrderCharge, -(Salad + Fee)), (LedgerEntryType.Adjustment, -(Salad + 30_000))],
            entries.Select(entry => (entry.Type, entry.Amount)));
        var total = 2 * Salad + 30_000 + Fee;
        Assert.Equal(total, (await db.Orders.SingleAsync(row => row.Id == order, Ct)).Total);
        Assert.Equal(-total, entries.Sum(entry => entry.Amount));
        Assert.Equal(total, (await CustomerDebt.ComputeAsync(db, seed.Customers[0], null, Ct)).Total);
    }

    [Fact]
    public async Task LessFood_PositiveAdjustment_SameTotal_NoEntry()
    {
        var (seed, order) = await ClosedOrderAsync([new(s => s.SaladItemId, 3)]);

        Assert.Null((await EditAsync(seed, order, [new(seed.SaladItemId, 1)])).Error);
        Assert.Null((await EditAsync(seed, order, [new(seed.SaladItemId, 1)], comment: "eshik oldida")).Error);

        await using var db = fixture.CreateContext(seed.CookId);
        var adjustments = await db.LedgerEntries.Where(entry => entry.Type == LedgerEntryType.Adjustment).Select(entry => entry.Amount).ToListAsync(Ct);
        Assert.Equal([2 * Salad], adjustments);
        Assert.Equal(Salad + Fee, (await CustomerDebt.ComputeAsync(db, seed.Customers[0], null, Ct)).Total);
    }

    [Fact]
    public async Task FreeDeliveryBonus_IsKept_NotRecomputed()
    {
        var (seed, order) = await ClosedOrderAsync(rule: (BonusType.FreeDelivery, null));
        await using (var before = fixture.CreateContext(seed.CookId))
        {
            var closed = await before.Orders.SingleAsync(row => row.Id == order, Ct);
            Assert.Equal((0L, Salad), (closed.DeliveryFee, closed.Total));
        }

        Assert.Null((await EditAsync(seed, order, [new(seed.SaladItemId, 2)])).Error);

        await using var db = fixture.CreateContext(seed.CookId);
        var edited = await db.Orders.SingleAsync(row => row.Id == order, Ct);
        Assert.Equal((2 * Salad, 0L, 0L, 2 * Salad), (edited.Subtotal, edited.DeliveryFee, edited.Discount, edited.Total));
        Assert.Equal(1, await db.BonusApplications.CountAsync(Ct));
        Assert.Equal(2 * Salad, (await CustomerDebt.ComputeAsync(db, seed.Customers[0], null, Ct)).Total);
    }

    [Fact]
    public async Task DiscountBonus_IsKept_AndNeverAboveTheNewAmount()
    {
        var (seed, order) = await ClosedOrderAsync([new(s => s.PlovItemId, 1)], rule: (BonusType.Discount, 50));
        long discount;
        await using (var before = fixture.CreateContext(seed.CookId))
        {
            discount = (await before.Orders.SingleAsync(row => row.Id == order, Ct)).Discount;
            Assert.Equal(15_000, discount);
        }

        Assert.Null((await EditAsync(seed, order, [new(seed.PlovItemId, 2)])).Error);
        await using (var db = fixture.CreateContext(seed.CookId))
        {
            var edited = await db.Orders.SingleAsync(row => row.Id == order, Ct);
            Assert.Equal((60_000L, Fee, discount, 60_000 + Fee - discount), (edited.Subtotal, edited.DeliveryFee, edited.Discount, edited.Total));
            var applied = await db.BonusApplications.SingleAsync(Ct);
            Assert.Equal(15_000, applied.Amount);
        }

        // Down to one salad: 12 000 + 5 000 is above the kept 15 000 discount, so it stays 15 000.
        Assert.Null((await EditAsync(seed, order, [new(seed.SaladItemId, 1)])).Error);
        await using var after = fixture.CreateContext(seed.CookId);
        var small = await after.Orders.SingleAsync(row => row.Id == order, Ct);
        Assert.Equal((Salad, 15_000L, Salad + Fee - 15_000), (small.Subtotal, small.Discount, small.Total));
        Assert.Equal(-small.Total, await after.LedgerEntries.Where(entry => entry.OrderId == order).SumAsync(entry => entry.Amount, Ct));
    }

    [Fact]
    public async Task AddressChange_IsRefused()
    {
        var (seed, order) = await ClosedOrderAsync();
        var other = await OrderSeed.AddSharedAddressAsync(fixture, seed.CookId, Ct);

        var result = await EditAsync(seed, order, [new(seed.SaladItemId, 2)], addressId: other);

        Assert.Equal(OrderError.OrderAddressLocked, result.Error);
        await using var db = fixture.CreateContext(seed.CookId);
        Assert.Equal(0, await db.LedgerEntries.CountAsync(entry => entry.Type == LedgerEntryType.Adjustment, Ct));
    }

    [Fact]
    public async Task WithoutPermission_ClosedMenuStaysLocked()
    {
        var (seed, order) = await ClosedOrderAsync();

        await using var db = fixture.CreateContext(seed.CookId);
        var result = await new OrderService(db, _clock).ChangeAsync(
            order, new ChangeOrderRequest(seed.AddressId, [new(seed.SaladItemId, 2)], OrderPaymentMethod.Cash, null), Ct);

        Assert.Equal(OrderError.OrderNotEditable, result.Error);
    }

    [Fact]
    public async Task DeliveredMenu_OrCancelledOrder_NotEditable()
    {
        var (seed, order) = await ClosedOrderAsync();
        await using (var db = fixture.CreateContext(seed.CookId))
        {
            Assert.Null((await new OrderService(db, _clock).CancelAsync(order, Ct, allowClosedMenu: true)).Error);
        }

        Assert.Equal(OrderError.OrderNotEditable, (await EditAsync(seed, order, [new(seed.SaladItemId, 2)])).Error);

        var (seed2, order2) = await ClosedOrderAsync();
        await using (var platform = fixture.CreateContext(cookId: null))
        {
            await platform.DailyMenus.IgnoreQueryFilters().Where(menu => menu.Id == seed2.MenuId)
                .ExecuteUpdateAsync(set => set.SetProperty(menu => menu.Status, MenuStatus.Delivered), Ct);
        }

        Assert.Equal(OrderError.OrderNotEditable, (await EditAsync(seed2, order2, [new(seed2.SaladItemId, 2)])).Error);
    }

    [Fact]
    public async Task PaidOrderGrows_UnpaidAgain_WithTheDifferenceLeft()
    {
        var (seed, order) = await ClosedOrderAsync();
        await PayOrderAsync(seed, order);

        Assert.Null((await EditAsync(seed, order, [new(seed.SaladItemId, 2)])).Error);

        await using var db = fixture.CreateContext(seed.CookId);
        Assert.Equal(PaidStatus.Unpaid, (await db.Orders.SingleAsync(row => row.Id == order, Ct)).PaidStatus);
        Assert.Equal(Salad, (await CustomerPayments.UnpaidOrdersAsync(db, seed.Customers[0], Ct)).Single().Remaining);
        Assert.Equal(Salad, (await CustomerDebt.ComputeAsync(db, seed.Customers[0], null, Ct)).Total);
    }

    [Fact]
    public async Task PaidOrderShrinks_StaysPaid_TheExtraIsACredit()
    {
        var (seed, order) = await ClosedOrderAsync([new(s => s.SaladItemId, 2)]);
        await PayOrderAsync(seed, order);

        Assert.Null((await EditAsync(seed, order, [new(seed.SaladItemId, 1)])).Error);

        await using var db = fixture.CreateContext(seed.CookId);
        Assert.Equal(PaidStatus.Paid, (await db.Orders.SingleAsync(row => row.Id == order, Ct)).PaidStatus);
        var debt = await CustomerDebt.ComputeAsync(db, seed.Customers[0], null, Ct);
        Assert.Equal((Salad, 0L), (debt.LedgerBalance, debt.Total));
    }

    [Fact]
    public async Task EditedThenCancelled_TheWholeChargeIsReversed_PaymentsStayACredit()
    {
        var (seed, order) = await ClosedOrderAsync();
        await PayOrderAsync(seed, order);
        Assert.Null((await EditAsync(seed, order, [new(seed.SaladItemId, 2)])).Error);

        await using (var db = fixture.CreateContext(seed.CookId))
        {
            Assert.Null((await new OrderService(db, _clock).CancelAsync(order, Ct, allowClosedMenu: true)).Error);
        }

        await using var check = fixture.CreateContext(seed.CookId);
        var debt = await CustomerDebt.ComputeAsync(check, seed.Customers[0], null, Ct);
        Assert.Equal((Salad + Fee, 0L), (debt.LedgerBalance, debt.Total)); // the first payment comes back as a credit
        Assert.Equal(0, await check.LedgerEntries.Where(entry => entry.OrderId == order && entry.Type != LedgerEntryType.Payment).SumAsync(entry => entry.Amount, Ct));
    }

    [Fact]
    public async Task OverTheCreditLimit_OnlyWarns_EvenWhenTheCookBlocks()
    {
        var (seed, order) = await ClosedOrderAsync(method: OrderPaymentMethod.Credit, creditLimit: 20_000);

        var result = await EditAsync(seed, order, [new(seed.SaladItemId, 2)], method: OrderPaymentMethod.Credit);

        Assert.Null(result.Error);
        Assert.True(result.CreditLimitExceeded);
        Assert.Equal(2 * Salad + Fee, result.CreditDebt);
    }

    [Fact]
    public async Task WithinTheCreditLimit_NoWarning_TheOrderIsNotCountedTwice()
    {
        var (seed, order) = await ClosedOrderAsync(method: OrderPaymentMethod.Credit, creditLimit: 30_000);

        var result = await EditAsync(seed, order, [new(seed.SaladItemId, 2)], method: OrderPaymentMethod.Credit);

        Assert.Null(result.Error);
        Assert.False(result.CreditLimitExceeded);
    }

    [Fact]
    public async Task NotEnoughPortions_TheWholeEditIsRefused()
    {
        var (seed, order) = await ClosedOrderAsync([new(s => s.PlovItemId, 1)], plovLimit: 2);

        var result = await EditAsync(seed, order, [new(seed.PlovItemId, 3)]);

        Assert.Equal(OrderError.SoldOut, result.Error);
        await using var db = fixture.CreateContext(seed.CookId);
        Assert.Equal(0, await db.LedgerEntries.CountAsync(entry => entry.Type == LedgerEntryType.Adjustment, Ct));
        Assert.Equal(30_000 + Fee, (await db.Orders.SingleAsync(row => row.Id == order, Ct)).Total);
    }

    [Fact]
    public async Task EditAndPaymentAtOnce_NoDeadlock_LedgerAddsUp()
    {
        var (seed, order) = await ClosedOrderAsync();
        using var start = new Barrier(2);

        await Task.WhenAll(
            Task.Run(async () =>
            {
                start.SignalAndWait(Ct);
                Assert.Null((await EditAsync(seed, order, [new(seed.SaladItemId, 3)])).Error);
            }, Ct),
            Task.Run(async () =>
            {
                start.SignalAndWait(Ct);
                await using var db = fixture.CreateContext(seed.CookId);
                Assert.Null((await new CustomerPayments(db, _clock)
                    .RecordAsync(seed.Customers[0], Guid.NewGuid(), 10_000, PaymentMethod.Cash, null, seed.OwnerUserId, Ct)).Error);
            }, Ct));

        await using var check = fixture.CreateContext(seed.CookId);
        Assert.Equal(3 * Salad + Fee - 10_000, (await CustomerDebt.ComputeAsync(check, seed.Customers[0], null, Ct)).Total);
    }

    private sealed record Line(Func<OrderSeed, long> Item, int Qty);

    private async Task<(OrderSeed Seed, long Order)> ClosedOrderAsync(
        Line[]? lines = null,
        (BonusType Type, int? Percent)? rule = null,
        OrderPaymentMethod method = OrderPaymentMethod.Cash,
        long? creditLimit = null,
        int? plovLimit = null)
    {
        _clock.Now = OrderSeed.Now;
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: plovLimit, creditAllowed: true, creditBlock: true, creditLimit: creditLimit);
        if (rule is { } bonus)
        {
            await using var db = fixture.CreateContext(seed.CookId);
            db.BonusRules.Add(new BonusRule
            {
                CookId = seed.CookId, AddressId = seed.AddressId, Type = bonus.Type, Threshold = 1, Active = true,
                Value = bonus.Percent is int p ? $$"""{"percent": {{p}}}""" : null,
            });
            await db.SaveChangesAsync(Ct);
        }

        var order = await DebtSeed.PlaceAsync(
            fixture, seed, _clock, seed.MenuId, seed.Customers[0],
            (lines ?? [new(s => s.SaladItemId, 1)]).Select(line => new OrderLine(line.Item(seed), line.Qty)).ToList(), method, Ct);
        _clock.Now = seed.DeadlineAt.AddSeconds(1);
        await DebtSeed.CloseDueAsync(fixture, seed, _clock, Ct);
        return (seed, order.Id);
    }

    private async Task<OrderResult> EditAsync(
        OrderSeed seed, long order, IReadOnlyList<OrderLine> lines, long? addressId = null, string? comment = null,
        OrderPaymentMethod method = OrderPaymentMethod.Cash)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        return await new OrderService(db, _clock).ChangeAsync(
            order, new ChangeOrderRequest(addressId ?? seed.AddressId, lines, method, comment), Ct,
            allowClosedMenu: true, actorUserId: seed.OwnerUserId);
    }

    private async Task PayOrderAsync(OrderSeed seed, long order)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        Assert.Equal([order], (await new OrderPayments(db, _clock).MarkOrderPaidAsync(order, PaymentMethod.Cash, seed.OwnerUserId, Ct)).PaidOrderIds);
    }
}
