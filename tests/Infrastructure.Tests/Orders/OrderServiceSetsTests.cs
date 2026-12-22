using Microsoft.EntityFrameworkCore;
using Preppa.Domain.Finance;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;
using Preppa.Infrastructure.Audit;
using Preppa.Infrastructure.Orders;

namespace Preppa.Infrastructure.Tests.Orders;

/// <summary>
/// Step 17 orders (SPEC "Setlar" → "Porsiya hisobi"): a set line takes its own row and each component's row (listed or
/// hidden) in one id-ordered pass; the shared pool holds across sets and dishes sold alone in both modes; a sold-out
/// component rejects the set with that dish as the reason; changes and cancels move the same expanded portions.
/// </summary>
public sealed class OrderServiceSetsTests(PostgresFixture fixture)
{
    private readonly TestClock _clock = new(OrderSeed.Now);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SetLine_PricedAsTheSet_TakesItsRowAndEachComponent()
    {
        var (seed, sets) = await SeedAsync(MenuSellMode.Mixed, plovLimit: null);

        var placed = await PlaceAsync(seed, seed.Customers[0], (sets.LunchRowId, 2), (seed.SaladItemId, 1));

        Assert.Null(placed.Error);
        Assert.Equal((2 * SetSeed.Lunch + 12_000, 2 * SetSeed.Lunch + 12_000 + 5_000), (placed.Order!.Subtotal, placed.Order.Total));
        await using var db = fixture.CreateContext(seed.CookId);
        var line = await db.OrderItems.SingleAsync(item => item.OrderId == placed.Order.Id && item.MenuItemId == sets.LunchRowId, Ct);
        Assert.Equal((2, SetSeed.Lunch, 2 * SetSeed.Lunch), (line.Qty, line.UnitPrice, line.LineTotal));
        Assert.Equal((2, 2, 4, 1), await SoldAsync(seed, sets.LunchRowId, seed.PlovItemId, sets.BreadRowId, seed.SaladItemId));
    }

    [Fact]
    public async Task HiddenRow_CannotBeOrderedAlone()
    {
        var (seed, sets) = await SeedAsync(MenuSellMode.Sets, plovLimit: null);

        Assert.Equal(OrderError.ItemNotOnMenu, (await PlaceAsync(seed, seed.Customers[0], (sets.BreadRowId, 1))).Error);
        Assert.Equal(OrderError.ItemNotOnMenu, (await PlaceAsync(seed, seed.Customers[0], (seed.PlovItemId, 1))).Error);
        Assert.Equal(0, await OrderCountAsync(seed));
    }

    [Fact]
    public async Task Mixed_PlovLimit20_12SetsAnd8Alone_The21stIsRefused()
    {
        var (seed, sets) = await SeedAsync(MenuSellMode.Mixed, plovLimit: 20, customers: 3);

        Assert.Null((await PlaceAsync(seed, seed.Customers[0], (sets.LunchRowId, 12))).Error);
        Assert.Null((await PlaceAsync(seed, seed.Customers[1], (seed.PlovItemId, 8))).Error);
        var refused = await PlaceAsync(seed, seed.Customers[2], (sets.LunchRowId, 1));

        Assert.Equal(OrderError.SoldOut, refused.Error);
        Assert.Equal([sets.LunchRowId], refused.SoldOutMenuItemIds);
        Assert.Equal([new SoldOutLine(sets.LunchRowId, "Plov")], refused.SoldOutLines);
        Assert.Equal((12, 20, 24), await SoldAsync(seed, sets.LunchRowId, seed.PlovItemId, sets.BreadRowId));
    }

    [Fact]
    public async Task Sets_TwoSetsShareTheHiddenPlov_20Pass_The21stIsRefused()
    {
        var (seed, sets) = await SeedAsync(MenuSellMode.Sets, plovLimit: 20, customers: 3);

        Assert.Null((await PlaceAsync(seed, seed.Customers[0], (sets.LunchRowId, 10))).Error);
        Assert.Null((await PlaceAsync(seed, seed.Customers[1], (sets.BigRowId, 5))).Error); // 2 plov each
        var refused = await PlaceAsync(seed, seed.Customers[2], (sets.LunchRowId, 1), (sets.BigRowId, 1));

        Assert.Equal(OrderError.SoldOut, refused.Error);
        Assert.Equal([sets.LunchRowId, sets.BigRowId], refused.SoldOutMenuItemIds);
        Assert.All(refused.SoldOutLines, line => Assert.Equal("Plov", line.Reason));
        Assert.Equal((10, 5, 20, 5), await SoldAsync(seed, sets.LunchRowId, sets.BigRowId, seed.PlovItemId, seed.SaladItemId));
    }

    [Theory]
    [InlineData(MenuSellMode.Mixed)]
    [InlineData(MenuSellMode.Sets)]
    public async Task ComponentMarkedSoldOut_SetRefused_ReasonNamesTheDish(MenuSellMode mode)
    {
        var (seed, sets) = await SeedAsync(mode, plovLimit: null);
        await MarkSoldOutAsync(seed, sets.BreadRowId);

        var refused = await PlaceAsync(seed, seed.Customers[0], (sets.LunchRowId, 1));

        Assert.Equal(OrderError.SoldOut, refused.Error);
        Assert.Equal([new SoldOutLine(sets.LunchRowId, "Non")], refused.SoldOutLines);
        Assert.Equal((0, 0), await SoldAsync(seed, sets.LunchRowId, seed.PlovItemId));
    }

    [Fact]
    public async Task SetRowItself_SoldOut_ReasonIsSet_DishAloneHasNoReason()
    {
        var (seed, sets) = await SeedAsync(MenuSellMode.Mixed, plovLimit: 1, lunchLimit: 1, customers: 2);
        Assert.Null((await PlaceAsync(seed, seed.Customers[0], (sets.LunchRowId, 1))).Error);

        var refused = await PlaceAsync(seed, seed.Customers[1], (sets.LunchRowId, 1), (seed.PlovItemId, 1));

        Assert.Equal(OrderError.SoldOut, refused.Error);
        Assert.Equal([new SoldOutLine(sets.LunchRowId, "set"), new SoldOutLine(seed.PlovItemId, null)], refused.SoldOutLines); // the set's own limit beats its plov
    }

    [Fact]
    public async Task Change_SetTwoToOne_AndSwapForPlovAlone_MovesExactPortions()
    {
        var (seed, sets) = await SeedAsync(MenuSellMode.Mixed, plovLimit: 3);
        var placed = await PlaceAsync(seed, seed.Customers[0], (sets.LunchRowId, 2));

        Assert.Null((await ChangeAsync(seed, placed.Order!.Id, (sets.LunchRowId, 1))).Error);
        Assert.Equal((1, 1, 2), await SoldAsync(seed, sets.LunchRowId, seed.PlovItemId, sets.BreadRowId));

        Assert.Null((await ChangeAsync(seed, placed.Order.Id, (seed.PlovItemId, 3))).Error); // the set's plov is released first
        Assert.Equal((0, 3, 0), await SoldAsync(seed, sets.LunchRowId, seed.PlovItemId, sets.BreadRowId));
    }

    [Fact]
    public async Task Change_NotEnough_WholeChangeRefused_NothingMoves()
    {
        var (seed, sets) = await SeedAsync(MenuSellMode.Mixed, plovLimit: 3);
        var placed = await PlaceAsync(seed, seed.Customers[0], (sets.LunchRowId, 1), (seed.SaladItemId, 1));

        var refused = await ChangeAsync(seed, placed.Order!.Id, (sets.BigRowId, 2)); // 4 plov
        Assert.Equal(OrderError.SoldOut, refused.Error);
        Assert.Equal([new SoldOutLine(sets.BigRowId, "Plov")], refused.SoldOutLines);
        Assert.Equal((1, 0, 1, 2, 1), await SoldAsync(seed, sets.LunchRowId, sets.BigRowId, seed.PlovItemId, sets.BreadRowId, seed.SaladItemId));
    }

    [Fact]
    public async Task Cancel_ReleasesEveryExpandedPortion()
    {
        var (seed, sets) = await SeedAsync(MenuSellMode.Sets, plovLimit: 10);
        var placed = await PlaceAsync(seed, seed.Customers[0], (sets.LunchRowId, 2), (sets.BigRowId, 1));
        Assert.Equal((2, 1, 4, 4, 1), await SoldAsync(seed, sets.LunchRowId, sets.BigRowId, seed.PlovItemId, sets.BreadRowId, seed.SaladItemId));

        await using (var db = fixture.CreateContext(seed.CookId))
        {
            Assert.Null((await new OrderCancellation(db, _clock).CancelAsync(placed.Order!.Id, Ct)).Error);
        }

        Assert.Equal((0, 0, 0, 0, 0), await SoldAsync(seed, sets.LunchRowId, sets.BigRowId, seed.PlovItemId, sets.BreadRowId, seed.SaladItemId));
    }

    [Fact]
    public async Task SameClientRequestId_OneOrder_PoolTakenOnce()
    {
        var (seed, sets) = await SeedAsync(MenuSellMode.Mixed, plovLimit: null);
        var id = Guid.NewGuid();

        var first = await PlaceAsync(seed, seed.Customers[0], id, (sets.LunchRowId, 1));
        var again = await PlaceAsync(seed, seed.Customers[0], id, (sets.LunchRowId, 1));

        Assert.Equal(first.Order!.Id, again.Order!.Id);
        Assert.Equal((1, 1, 2), await SoldAsync(seed, sets.LunchRowId, seed.PlovItemId, sets.BreadRowId));
    }

    [Fact]
    public async Task AfterClose_EditToMoreSets_TakesThePool_AndChargesTheDifference()
    {
        _clock.Now = OrderSeed.Now;
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: 2);
        var sets = await SetSeed.AddAsync(fixture, seed, MenuSellMode.Mixed, Ct);
        var order = await DebtSeed.PlaceAsync(fixture, seed, _clock, seed.MenuId, seed.Customers[0], [new OrderLine(sets.LunchRowId, 1)], OrderPaymentMethod.Cash, Ct);
        _clock.Now = seed.DeadlineAt.AddSeconds(1);
        await DebtSeed.CloseDueAsync(fixture, seed, _clock, Ct);

        await using (var db = fixture.CreateContext(seed.CookId))
        {
            var charge = await db.LedgerEntries.SingleAsync(entry => entry.OrderId == order.Id, Ct);
            Assert.Equal((LedgerEntryType.OrderCharge, -(SetSeed.Lunch + 5_000)), (charge.Type, charge.Amount));
            var service = new OrderChanges(db, _clock);
            Assert.Null((await service.ChangeAsync(
                order.Id, new ChangeOrderRequest(seed.AddressId, [new(sets.LunchRowId, 2)], OrderPaymentMethod.Cash, null), Ct,
                allowClosedMenu: true, actorUserId: seed.OwnerUserId)).Error);
        }

        Assert.Equal((2, 2, 4), await SoldAsync(seed, sets.LunchRowId, seed.PlovItemId, sets.BreadRowId));
        await using (var db = fixture.CreateContext(seed.CookId))
        {
            Assert.Equal(-(2 * SetSeed.Lunch + 5_000), await db.LedgerEntries.Where(entry => entry.OrderId == order.Id).SumAsync(entry => entry.Amount, Ct));
            var refused = await new OrderChanges(db, _clock).ChangeAsync(
                order.Id, new ChangeOrderRequest(seed.AddressId, [new(sets.LunchRowId, 3)], OrderPaymentMethod.Cash, null), Ct,
                allowClosedMenu: true, actorUserId: seed.OwnerUserId);
            Assert.Equal(OrderError.SoldOut, refused.Error);
        }
    }

    /// <summary>The <c>mixed</c> menu where plov is sold only inside sets (<c>listed = false</c>): the same pool.</summary>
    [Fact]
    public async Task Mixed_PlovOnlyInsideSets_TwoSetsShare20_The21stIsRefused_NothingMoves()
    {
        var (seed, sets) = await SeedAsync(MenuSellMode.Mixed, plovLimit: 20, customers: 3);
        await using (var db = fixture.CreateContext(seed.CookId))
        {
            await db.DailyMenuItems.Where(item => item.Id == seed.PlovItemId).ExecuteUpdateAsync(set => set.SetProperty(item => item.Listed, false), Ct);
        }

        Assert.Equal(OrderError.ItemNotOnMenu, (await PlaceAsync(seed, seed.Customers[2], (seed.PlovItemId, 1))).Error);
        Assert.Null((await PlaceAsync(seed, seed.Customers[0], (sets.LunchRowId, 10))).Error);
        Assert.Null((await PlaceAsync(seed, seed.Customers[1], (sets.BigRowId, 5))).Error); // 2 plov each
        var refused = await PlaceAsync(seed, seed.Customers[2], (sets.LunchRowId, 1));

        Assert.Equal(OrderError.SoldOut, refused.Error);
        Assert.Equal([new SoldOutLine(sets.LunchRowId, "Plov")], refused.SoldOutLines);
        Assert.Equal((10, 5, 20, 20, 5), await SoldAsync(seed, sets.LunchRowId, sets.BigRowId, seed.PlovItemId, sets.BreadRowId, seed.SaladItemId));
        Assert.Equal(2, await OrderCountAsync(seed));
    }

    [Fact]
    public async Task AfterClose_PaidSetOrder_ShrinkRefunds_GrowIsUnpaid_CancelReversesAndReleases()
    {
        const long fee = 5_000;
        var (seed, sets) = await SeedAsync(MenuSellMode.Mixed, plovLimit: 10);
        var order = (await PlaceAsync(seed, seed.Customers[0], (sets.LunchRowId, 2))).Order!.Id;
        await CloseAsync(seed);
        await using (var db = fixture.CreateContext(seed.CookId))
        {
            Assert.Equal([order], (await new OrderPayments(db, _clock).MarkOrderPaidAsync(order, PaymentMethod.Cash, AuditActor.Cook(seed.OwnerUserId), Ct)).PaidOrderIds);
        }

        var shrunk = await ChangeClosedAsync(seed, order, (sets.LunchRowId, 1));

        Assert.Equal((null, SetSeed.Lunch), (shrunk.Error, shrunk.Refunded));
        await AssertMoneyAsync(seed, order, PaidStatus.Paid, paid: SetSeed.Lunch + fee, unpaid: 0);
        Assert.Equal((1, 1, 2), await SoldAsync(seed, sets.LunchRowId, seed.PlovItemId, sets.BreadRowId));

        Assert.Null((await ChangeClosedAsync(seed, order, (sets.LunchRowId, 3))).Error);
        await AssertMoneyAsync(seed, order, PaidStatus.Unpaid, paid: SetSeed.Lunch + fee, unpaid: 2 * SetSeed.Lunch);

        await using (var db = fixture.CreateContext(seed.CookId))
        {
            var cancelled = await new OrderCancellation(db, _clock).CancelAsync(order, Ct, allowClosedMenu: true, actorUserId: seed.OwnerUserId);
            Assert.Equal((null, SetSeed.Lunch + fee), (cancelled.Error, cancelled.Refunded));
        }

        await AssertMoneyAsync(seed, order, PaidStatus.Unpaid, paid: 0, unpaid: 0);
        await using (var db = fixture.CreateContext(seed.CookId))
        {
            Assert.Equal(0, await db.LedgerEntries.Where(entry => entry.OrderId == order).SumAsync(entry => entry.Amount, Ct));
        }

        Assert.Equal((0, 0, 0), await SoldAsync(seed, sets.LunchRowId, seed.PlovItemId, sets.BreadRowId));
    }

    [Fact]
    public async Task CloseRunTwice_SetOrders_OneChargeEachByTotal()
    {
        var (seed, sets) = await SeedAsync(MenuSellMode.Mixed, plovLimit: null, customers: 2);
        var first = (await PlaceAsync(seed, seed.Customers[0], (sets.LunchRowId, 2))).Order!;
        var second = (await PlaceAsync(seed, seed.Customers[1], (sets.BigRowId, 1), (seed.SaladItemId, 1))).Order!;

        await CloseAsync(seed);
        await CloseAsync(seed);

        await using var db = fixture.CreateContext(seed.CookId);
        var entries = await db.LedgerEntries.OrderBy(entry => entry.OrderId).ToListAsync(Ct);
        Assert.Equal(
            [(first.Id, LedgerEntryType.OrderCharge, -first.Total), (second.Id, LedgerEntryType.OrderCharge, -second.Total)],
            entries.Select(entry => (entry.OrderId!.Value, entry.Type, entry.Amount)));
    }

    // ---- Concurrency: the last portions, taken at once by sets and dishes alone ----

    [Fact]
    public async Task Mixed_Parallel_LastPortionsBySetsAndAlone_NeverOverLimit()
    {
        var (seed, sets) = await SeedAsync(MenuSellMode.Mixed, plovLimit: 5, customers: 24);
        using var start = new Barrier(24);

        var results = await Task.WhenAll(seed.Customers.Select((customer, i) => Task.Run(async () =>
        {
            start.SignalAndWait(Ct);
            return await PlaceAsync(seed, customer, (i % 3) switch
            {
                0 => [(sets.LunchRowId, 1)],
                1 => [(seed.PlovItemId, 1), (seed.SaladItemId, 1)],
                _ => [(seed.SaladItemId, 1), (sets.LunchRowId, 1)],
            });
        }, Ct)));

        Assert.All(results, result => Assert.True(result.Error is null or OrderError.SoldOut, result.Error?.ToString()));
        Assert.Equal(5, results.Count(result => result.Error is null));
        var (lunch, plov, bread) = await SoldAsync(seed, sets.LunchRowId, seed.PlovItemId, sets.BreadRowId);
        Assert.Equal(5, plov);
        Assert.Equal(2 * lunch, bread);
        await AssertSoldMatchesOrdersAsync(seed, sets);
    }

    [Fact]
    public async Task Sets_Parallel_TwoSetsShareTheHiddenPool_NoDeadlock_NeverOverLimit()
    {
        var (seed, sets) = await SeedAsync(MenuSellMode.Sets, plovLimit: 9, customers: 24, breadLimit: 8);
        using var start = new Barrier(24);

        var results = await Task.WhenAll(seed.Customers.Select((customer, i) => Task.Run(async () =>
        {
            start.SignalAndWait(Ct);
            return await PlaceAsync(seed, customer, i % 2 == 0
                ? [(sets.LunchRowId, 1), (sets.BigRowId, 1)]
                : [(sets.BigRowId, 1)]);
        }, Ct)));

        Assert.All(results, result => Assert.True(result.Error is null or OrderError.SoldOut, result.Error?.ToString()));
        var (plov, bread) = await SoldAsync(seed, seed.PlovItemId, sets.BreadRowId);
        Assert.True(plov <= 9 && bread <= 8, $"plov {plov}, bread {bread}");
        Assert.True(plov >= 8, $"the pool should be nearly used up: plov {plov}"); // 3 or 2 plov per order: at most one left
        await AssertSoldMatchesOrdersAsync(seed, sets);
    }

    private async Task AssertSoldMatchesOrdersAsync(OrderSeed seed, SetRows sets)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        var lines = await db.OrderItems.Where(item => db.Orders.Any(order => order.Id == item.OrderId && order.MenuId == seed.MenuId && order.Status != OrderStatus.Cancelled))
            .GroupBy(item => item.MenuItemId).Select(group => new { group.Key, Qty = group.Sum(item => item.Qty) })
            .ToDictionaryAsync(row => row.Key, row => row.Qty, Ct);
        int Q(long id) => lines.GetValueOrDefault(id);
        Assert.Equal(
            (Q(sets.LunchRowId), Q(sets.BigRowId), Q(seed.PlovItemId) + Q(sets.LunchRowId) + 2 * Q(sets.BigRowId), 2 * Q(sets.LunchRowId), Q(seed.SaladItemId) + Q(sets.BigRowId)),
            await SoldAsync(seed, sets.LunchRowId, sets.BigRowId, seed.PlovItemId, sets.BreadRowId, seed.SaladItemId));
    }

    private async Task CloseAsync(OrderSeed seed)
    {
        _clock.Now = seed.DeadlineAt.AddSeconds(1);
        await DebtSeed.CloseDueAsync(fixture, seed, _clock, Ct);
    }

    private async Task<OrderResult> ChangeClosedAsync(OrderSeed seed, long orderId, params (long Item, int Qty)[] lines)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        return await new OrderChanges(db, _clock).ChangeAsync(
            orderId, new ChangeOrderRequest(seed.AddressId, [.. lines.Select(line => new OrderLine(line.Item, line.Qty))], OrderPaymentMethod.Cash, Comment: null), Ct,
            allowClosedMenu: true, actorUserId: seed.OwnerUserId);
    }

    private async Task AssertMoneyAsync(OrderSeed seed, long orderId, PaidStatus status, long paid, long unpaid)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        Assert.Equal(status, (await db.Orders.SingleAsync(row => row.Id == orderId, Ct)).PaidStatus);
        Assert.Equal(paid, await OrderLedger.PaidAsync(db, orderId, Ct));
        Assert.Equal(unpaid, (await CustomerDebt.ComputeAsync(db, seed.Customers[0], Ct)).Total);
    }

    private async Task<(OrderSeed Seed, SetRows Sets)> SeedAsync(
        MenuSellMode mode, int? plovLimit, int customers = 1, int? breadLimit = null, int? lunchLimit = null)
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: plovLimit, customers: customers);
        return (seed, await SetSeed.AddAsync(fixture, seed, mode, Ct, breadLimit, lunchLimit));
    }

    private Task<OrderResult> PlaceAsync(OrderSeed seed, long customer, params (long Item, int Qty)[] lines) =>
        PlaceAsync(seed, customer, Guid.NewGuid(), lines);

    private async Task<OrderResult> PlaceAsync(OrderSeed seed, long customer, Guid requestId, params (long Item, int Qty)[] lines)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        return await new OrderPlacement(db, _clock).PlaceAsync(
            new PlaceOrderRequest(requestId, seed.MenuId, customer, seed.AddressId, [.. lines.Select(line => new OrderLine(line.Item, line.Qty))],
                OrderPaymentMethod.Cash, Comment: null, CreatedBy: seed.OwnerUserId),
            Ct);
    }

    private async Task<OrderResult> ChangeAsync(OrderSeed seed, long orderId, params (long Item, int Qty)[] lines)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        return await new OrderChanges(db, _clock).ChangeAsync(
            orderId, new ChangeOrderRequest(seed.AddressId, [.. lines.Select(line => new OrderLine(line.Item, line.Qty))], OrderPaymentMethod.Cash, Comment: null), Ct);
    }

    private async Task MarkSoldOutAsync(OrderSeed seed, long rowId)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        await db.DailyMenuItems.Where(item => item.Id == rowId).ExecuteUpdateAsync(set => set.SetProperty(item => item.SoldOut, true), Ct);
    }

    private async Task<int[]> SoldArrayAsync(OrderSeed seed, long[] ids)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        var sold = await db.DailyMenuItems.Where(item => ids.Contains(item.Id)).ToDictionaryAsync(item => item.Id, item => item.SoldCount, Ct);
        return [.. ids.Select(id => sold[id])];
    }

    private async Task<(int, int)> SoldAsync(OrderSeed seed, long a, long b)
    {
        var s = await SoldArrayAsync(seed, [a, b]);
        return (s[0], s[1]);
    }

    private async Task<(int, int, int)> SoldAsync(OrderSeed seed, long a, long b, long c)
    {
        var s = await SoldArrayAsync(seed, [a, b, c]);
        return (s[0], s[1], s[2]);
    }

    private async Task<(int, int, int, int)> SoldAsync(OrderSeed seed, long a, long b, long c, long d)
    {
        var s = await SoldArrayAsync(seed, [a, b, c, d]);
        return (s[0], s[1], s[2], s[3]);
    }

    private async Task<(int, int, int, int, int)> SoldAsync(OrderSeed seed, long a, long b, long c, long d, long e)
    {
        var s = await SoldArrayAsync(seed, [a, b, c, d, e]);
        return (s[0], s[1], s[2], s[3], s[4]);
    }

    private async Task<int> OrderCountAsync(OrderSeed seed)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        return await db.Orders.CountAsync(order => order.MenuId == seed.MenuId, Ct);
    }
}
