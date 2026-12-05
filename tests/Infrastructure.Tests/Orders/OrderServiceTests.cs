using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Orders;
using Oshpazim.Infrastructure.Orders;

namespace Oshpazim.Infrastructure.Tests.Orders;

public sealed class OrderServiceTests(PostgresFixture fixture)
{
    private readonly TestClock _clock = new(OrderSeed.Now);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- Acceptance: deadline (SPEC "Qabul mezonlari": 1 second after the deadline is rejected) ----

    [Fact]
    public async Task Place_OneSecondAfterDeadline_IsRejectedAndChangesNothing()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        _clock.Now = seed.DeadlineAt.AddSeconds(1);

        var result = await PlaceAsync(seed, seed.Customers[0], (seed.PlovItemId, 1));

        Assert.Equal(OrderError.DeadlinePassed, result.Error);
        Assert.Equal(0, await SoldAsync(seed, seed.PlovItemId));
        Assert.Equal(0, await OrderCountAsync(seed));
    }

    [Fact]
    public async Task Place_AtTheDeadlineInstant_IsRejected()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        _clock.Now = seed.DeadlineAt;

        var result = await PlaceAsync(seed, seed.Customers[0], (seed.PlovItemId, 1));

        Assert.Equal(OrderError.DeadlinePassed, result.Error);
    }

    [Fact]
    public async Task Place_OneSecondBeforeDeadline_IsAccepted()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        _clock.Now = seed.DeadlineAt.AddSeconds(-1);

        var result = await PlaceAsync(seed, seed.Customers[0], (seed.PlovItemId, 1));

        Assert.Null(result.Error);
        Assert.True(result.Created);
    }

    // ---- Acceptance: limit 5, 6 parallel orders → 5 pass, 1 "sold out" ----

    [Fact]
    public async Task Place_SixParallelOrdersForLimitOfFive_FivePassOneSoldOut()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: 5, customers: 6);
        using var start = new Barrier(6);

        var results = await Task.WhenAll(seed.Customers.Select(customer => Task.Run(async () =>
        {
            start.SignalAndWait(Ct);
            return await PlaceAsync(seed, customer, (seed.PlovItemId, 1));
        }, Ct)));

        Assert.Equal(5, results.Count(result => result.Error is null));
        var soldOut = Assert.Single(results, result => result.Error is not null);
        Assert.Equal(OrderError.SoldOut, soldOut.Error);
        Assert.Equal([seed.PlovItemId], soldOut.SoldOutMenuItemIds);
        Assert.Equal(5, await SoldAsync(seed, seed.PlovItemId));
        Assert.Equal(5, await OrderCountAsync(seed));
    }

    // ---- Acceptance: the same client_request_id → one order ----

    [Fact]
    public async Task Place_SameClientRequestIdTwice_ReturnsTheSameOrder()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        var requestId = Guid.NewGuid();

        var first = await PlaceAsync(seed, seed.Customers[0], requestId, (seed.PlovItemId, 2));
        var second = await PlaceAsync(seed, seed.Customers[0], requestId, (seed.PlovItemId, 2));

        Assert.True(first.Created);
        Assert.False(second.Created);
        Assert.Null(second.Error);
        Assert.Equal(first.Order!.Id, second.Order!.Id);
        Assert.Equal(1, await OrderCountAsync(seed));
        Assert.Equal(2, await SoldAsync(seed, seed.PlovItemId));
    }

    [Fact]
    public async Task Place_SameClientRequestIdInParallel_CreatesOneOrder()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        var requestId = Guid.NewGuid();
        using var start = new Barrier(4);

        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(async () =>
        {
            start.SignalAndWait(Ct);
            return await PlaceAsync(seed, seed.Customers[0], requestId, (seed.PlovItemId, 1));
        }, Ct)));

        Assert.All(results, result => Assert.Null(result.Error));
        Assert.Single(results, result => result.Created);
        Assert.Single(results.Select(result => result.Order!.Id).Distinct());
        Assert.Equal(1, await OrderCountAsync(seed));
        Assert.Equal(1, await SoldAsync(seed, seed.PlovItemId));
    }

    // ---- One live order per (menu, customer) ----

    [Fact]
    public async Task Place_SecondOrderWithOtherRequestId_ConflictsWithExistingOrder()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        var first = await PlaceAsync(seed, seed.Customers[0], (seed.PlovItemId, 1));

        var second = await PlaceAsync(seed, seed.Customers[0], (seed.SaladItemId, 1));

        Assert.Equal(OrderError.AlreadyOrdered, second.Error);
        Assert.Equal(first.Order!.Id, second.ExistingOrderId);
        Assert.Equal(0, await SoldAsync(seed, seed.SaladItemId));
        Assert.Equal(1, await OrderCountAsync(seed));
    }

    [Fact]
    public async Task Place_TwoRequestIdsForSameCustomerInParallel_OneOrderOtherConflicts()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null);
        using var start = new Barrier(2);

        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(async () =>
        {
            start.SignalAndWait(Ct);
            return await PlaceAsync(seed, seed.Customers[0], (seed.PlovItemId, 1));
        }, Ct)));

        var created = Assert.Single(results, result => result.Created);
        var conflict = Assert.Single(results, result => result.Error is not null);
        Assert.Equal(OrderError.AlreadyOrdered, conflict.Error);
        Assert.Equal(created.Order!.Id, conflict.ExistingOrderId);
        Assert.Equal(1, await SoldAsync(seed, seed.PlovItemId));
    }

    [Fact]
    public async Task Place_AfterCancel_NewOrderIsAllowed()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        var first = await PlaceAsync(seed, seed.Customers[0], (seed.PlovItemId, 1));
        await CancelAsync(seed, first.Order!.Id);

        var second = await PlaceAsync(seed, seed.Customers[0], (seed.PlovItemId, 1));

        Assert.True(second.Created);
    }

    // ---- Amounts and one transaction ----

    [Fact]
    public async Task Place_ComputesAmountsFromMenuPricesAndAddressFee()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);

        var result = await PlaceAsync(seed, seed.Customers[0], (seed.PlovItemId, 2), (seed.SaladItemId, 1));

        var order = result.Order!;
        Assert.Equal(72_000, order.Subtotal);
        Assert.Equal(5_000, order.DeliveryFee);
        Assert.Equal(0, order.Discount);
        Assert.Equal(77_000, order.Total);
        Assert.Equal(OrderStatus.Accepted, order.Status);
        await using var db = fixture.CreateContext(seed.CookId);
        var items = await db.OrderItems.Where(item => item.OrderId == order.Id).OrderBy(item => item.MenuItemId).ToListAsync(Ct);
        Assert.Equal(
            [(seed.PlovItemId, 2, 30_000L, 60_000L), (seed.SaladItemId, 1, 12_000L, 12_000L)],
            items.Select(item => (item.MenuItemId, item.Qty, item.UnitPrice, item.LineTotal)));
    }

    [Fact]
    public async Task Place_OneLineSoldOut_NothingIsTakenOrSaved()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: 1);

        // The salad line is reserved first, then plov fails: the salad reservation must roll back too.
        var result = await PlaceAsync(seed, seed.Customers[0], (seed.SaladItemId, 3), (seed.PlovItemId, 2));

        Assert.Equal(OrderError.SoldOut, result.Error);
        Assert.Equal([seed.PlovItemId], result.SoldOutMenuItemIds);
        Assert.Equal(0, await SoldAsync(seed, seed.SaladItemId));
        Assert.Equal(0, await SoldAsync(seed, seed.PlovItemId));
        Assert.Equal(0, await OrderCountAsync(seed));
    }

    [Fact]
    public async Task Place_ItemMarkedSoldOutByCook_IsRejected()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null);
        await using (var db = fixture.CreateContext(seed.CookId))
        {
            await db.DailyMenuItems.Where(item => item.Id == seed.PlovItemId)
                .ExecuteUpdateAsync(set => set.SetProperty(item => item.SoldOut, true), Ct);
        }

        var result = await PlaceAsync(seed, seed.Customers[0], (seed.PlovItemId, 1));

        Assert.Equal(OrderError.SoldOut, result.Error);
    }

    [Theory]
    [InlineData(MenuStatus.Draft)]
    [InlineData(MenuStatus.Scheduled)]
    [InlineData(MenuStatus.Closed)]
    [InlineData(MenuStatus.Cancelled)]
    public async Task Place_MenuNotOpen_IsRejected(MenuStatus status)
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, status: status);

        var result = await PlaceAsync(seed, seed.Customers[0], (seed.PlovItemId, 1));

        Assert.Equal(OrderError.MenuNotOpen, result.Error);
    }

    [Fact]
    public async Task Place_ItemOfAnotherMenu_IsRejected()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        var other = await OrderSeed.CreateAsync(fixture, Ct);

        var result = await PlaceAsync(seed, seed.Customers[0], (other.PlovItemId, 1));

        Assert.Equal(OrderError.ItemNotOnMenu, result.Error);
        Assert.Equal(0, await SoldAsync(other, other.PlovItemId));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(100)]
    public async Task Place_InvalidQuantity_IsRejected(int qty)
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);

        var result = await PlaceAsync(seed, seed.Customers[0], (seed.PlovItemId, qty));

        Assert.Equal(OrderError.InvalidRequest, result.Error);
    }

    [Fact]
    public async Task Place_WithoutClientRequestId_IsRejected_NotMatchedToAnotherOrder()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, customers: 2);
        await PlaceAsync(seed, seed.Customers[0], Guid.Empty, (seed.PlovItemId, 1)).ContinueWith(_ => { }, Ct);

        var second = await PlaceAsync(seed, seed.Customers[1], Guid.Empty, (seed.SaladItemId, 1));

        Assert.Equal(OrderError.InvalidRequest, second.Error);
        Assert.Null(second.Order);
    }

    [Fact]
    public async Task Place_NoLinesOrDuplicateLines_IsRejected()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);

        Assert.Equal(OrderError.InvalidRequest, (await PlaceAsync(seed, seed.Customers[0])).Error);
        Assert.Equal(
            OrderError.InvalidRequest,
            (await PlaceAsync(seed, seed.Customers[0], (seed.PlovItemId, 1), (seed.PlovItemId, 1))).Error);
    }

    [Fact]
    public async Task Place_InactiveAddress_IsRejected()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        await using (var db = fixture.CreateContext(seed.CookId))
        {
            await db.Addresses.Where(address => address.Id == seed.AddressId)
                .ExecuteUpdateAsync(set => set.SetProperty(address => address.Active, false), Ct);
        }

        var result = await PlaceAsync(seed, seed.Customers[0], (seed.PlovItemId, 1));

        Assert.Equal(OrderError.AddressNotFound, result.Error);
    }

    // ---- Credit (nasiya) ----

    [Fact]
    public async Task Place_CreditWhenCookDoesNotAllowIt_IsRejected()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, creditAllowed: false);

        var result = await PlaceAsync(seed, seed.Customers[0], OrderPaymentMethod.Credit, (seed.PlovItemId, 1));

        Assert.Equal(OrderError.CreditNotAllowed, result.Error);
    }

    [Fact]
    public async Task Place_CreditOverLimitWhenCookBlocks_IsRejected()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, creditAllowed: true, creditBlock: true, creditLimit: 50_000);

        var result = await PlaceAsync(seed, seed.Customers[0], OrderPaymentMethod.Credit, (seed.PlovItemId, 2)); // 65 000

        Assert.Equal(OrderError.CreditLimitExceeded, result.Error);
        Assert.Equal(0, await SoldAsync(seed, seed.PlovItemId));
    }

    [Fact]
    public async Task Place_CreditOverLimitWhenCookWarns_IsAcceptedWithWarning()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, creditAllowed: true, creditBlock: false, creditLimit: 50_000);

        var result = await PlaceAsync(seed, seed.Customers[0], OrderPaymentMethod.Credit, (seed.PlovItemId, 2));

        Assert.True(result.Created);
        Assert.True(result.CreditLimitExceeded);
    }

    [Fact]
    public async Task Place_CreditCountsExistingDebt()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, creditAllowed: true, creditBlock: true, creditLimit: 50_000);
        await OrderSeed.AddLedgerEntryAsync(fixture, seed.CookId, seed.Customers[0], -30_000, Ct);

        var withinLimit = await PlaceAsync(seed, seed.Customers[0], OrderPaymentMethod.Credit, (seed.SaladItemId, 1)); // 30 000 + 17 000
        Assert.True(withinLimit.Created);
        Assert.False(withinLimit.CreditLimitExceeded);

        var other = await OrderSeed.CreateAsync(fixture, Ct, creditAllowed: true, creditBlock: true, creditLimit: 50_000);
        await OrderSeed.AddLedgerEntryAsync(fixture, other.CookId, other.Customers[0], -40_000, Ct);
        var blocked = await PlaceAsync(other, other.Customers[0], OrderPaymentMethod.Credit, (other.SaladItemId, 1)); // 40 000 + 17 000
        Assert.Equal(OrderError.CreditLimitExceeded, blocked.Error);
    }

    /// <summary>SPEC "Qarz" (step 6): open credit orders not in the ledger yet count towards the limit.</summary>
    [Fact]
    public async Task Place_CreditCountsOpenCreditOrdersNotInTheLedger()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, creditAllowed: true, creditBlock: true, creditLimit: 50_000);
        var open = await OtherMenuOrderAsync(seed, OrderPaymentMethod.Credit, OrderStatus.Accepted, total: 30_000);

        var blocked = await PlaceAsync(seed, seed.Customers[0], OrderPaymentMethod.Credit, (seed.SaladItemId, 2)); // 30 000 + 29 000

        Assert.Equal(OrderError.CreditLimitExceeded, blocked.Error);

        // Once the open order is in the ledger it counts once, as ledger debt: 30 000 + 17 000 fits.
        await using (var db = fixture.CreateContext(cookId: null))
        {
            db.LedgerEntries.Add(new LedgerEntry
            {
                CookId = seed.CookId, CookCustomerId = seed.Customers[0], Type = LedgerEntryType.OrderCharge, Amount = -30_000, OrderId = open,
            });
            await db.SaveChangesAsync(Ct);
        }

        var accepted = await PlaceAsync(seed, seed.Customers[0], OrderPaymentMethod.Credit, (seed.SaladItemId, 1));
        Assert.True(accepted.Created);
    }

    [Theory]
    [InlineData(OrderPaymentMethod.Cash, OrderStatus.Accepted)]
    [InlineData(OrderPaymentMethod.Credit, OrderStatus.Cancelled)]
    [InlineData(OrderPaymentMethod.Credit, OrderStatus.Delivered)]
    public async Task Place_CashCancelledOrDeliveredOrders_AreNotOpenCredit(OrderPaymentMethod method, OrderStatus status)
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, creditAllowed: true, creditBlock: true, creditLimit: 50_000);
        await OtherMenuOrderAsync(seed, method, status, total: 40_000);

        var result = await PlaceAsync(seed, seed.Customers[0], OrderPaymentMethod.Credit, (seed.SaladItemId, 2)); // 29 000

        Assert.True(result.Created);
        await using var db = fixture.CreateContext(seed.CookId);
        Assert.Equal(29_000, (await CustomerDebt.ComputeAsync(db, seed.Customers[0], exceptOrderId: null, Ct)).Total);
    }

    /// <summary>A change counts the order's new total once, not its old total as well.</summary>
    [Fact]
    public async Task Change_CreditCountsTheChangedOrderOnce()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, creditAllowed: true, creditBlock: true, creditLimit: 70_000);
        var placed = await PlaceAsync(seed, seed.Customers[0], OrderPaymentMethod.Credit, (seed.PlovItemId, 1)); // 35 000

        var grown = await ChangeAsync(seed, placed.Order!.Id, OrderPaymentMethod.Credit, (seed.PlovItemId, 2)); // 65 000, not 100 000

        Assert.Null(grown.Error);
        await using var db = fixture.CreateContext(seed.CookId);
        Assert.Equal(new CustomerDebt(0, 65_000), await CustomerDebt.ComputeAsync(db, seed.Customers[0], exceptOrderId: null, Ct));
    }

    [Fact]
    public async Task Place_CashOverCreditLimit_IsNotChecked()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, creditAllowed: true, creditBlock: true, creditLimit: 10_000);

        var result = await PlaceAsync(seed, seed.Customers[0], OrderPaymentMethod.Cash, (seed.PlovItemId, 2));

        Assert.True(result.Created);
        Assert.False(result.CreditLimitExceeded);
    }

    // ---- Change ----

    [Fact]
    public async Task Change_TakesIncreasesAndReleasesDecreases()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: 5);
        var placed = await PlaceAsync(seed, seed.Customers[0], (seed.PlovItemId, 3), (seed.SaladItemId, 1));

        var changed = await ChangeAsync(seed, placed.Order!.Id, (seed.PlovItemId, 1), (seed.SaladItemId, 4));

        Assert.Null(changed.Error);
        Assert.Equal(1, await SoldAsync(seed, seed.PlovItemId));
        Assert.Equal(4, await SoldAsync(seed, seed.SaladItemId));
        Assert.Equal((30_000 * 1) + (12_000 * 4), changed.Order!.Subtotal);
        Assert.Equal(changed.Order.Subtotal + 5_000, changed.Order.Total);
        await using var db = fixture.CreateContext(seed.CookId);
        var items = await db.OrderItems.Where(item => item.OrderId == placed.Order.Id).OrderBy(item => item.MenuItemId).ToListAsync(Ct);
        Assert.Equal([(seed.PlovItemId, 1), (seed.SaladItemId, 4)], items.Select(item => (item.MenuItemId, item.Qty)));
    }

    [Fact]
    public async Task Change_DroppingALine_ReleasesItsPortions()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        var placed = await PlaceAsync(seed, seed.Customers[0], (seed.PlovItemId, 2), (seed.SaladItemId, 1));

        var changed = await ChangeAsync(seed, placed.Order!.Id, (seed.SaladItemId, 1));

        Assert.Null(changed.Error);
        Assert.Equal(0, await SoldAsync(seed, seed.PlovItemId));
    }

    [Fact]
    public async Task Change_IncreaseBeyondLimit_RejectsWholeChange()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: 3);
        var placed = await PlaceAsync(seed, seed.Customers[0], (seed.PlovItemId, 2), (seed.SaladItemId, 3));

        // Salad decreases (released first by item order) and plov goes over the limit: nothing may change.
        var changed = await ChangeAsync(seed, placed.Order!.Id, (seed.PlovItemId, 4), (seed.SaladItemId, 1));

        Assert.Equal(OrderError.SoldOut, changed.Error);
        Assert.Equal([seed.PlovItemId], changed.SoldOutMenuItemIds);
        Assert.Equal(2, await SoldAsync(seed, seed.PlovItemId));
        Assert.Equal(3, await SoldAsync(seed, seed.SaladItemId));
        await using var db = fixture.CreateContext(seed.CookId);
        var order = await db.Orders.SingleAsync(row => row.Id == placed.Order.Id, Ct);
        Assert.Equal(placed.Order.Total, order.Total);
        var items = await db.OrderItems.Where(item => item.OrderId == placed.Order.Id).OrderBy(item => item.MenuItemId).ToListAsync(Ct);
        Assert.Equal([(seed.PlovItemId, 2), (seed.SaladItemId, 3)], items.Select(item => (item.MenuItemId, item.Qty)));
    }

    [Fact]
    public async Task Change_AfterDeadline_IsRejected()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        var placed = await PlaceAsync(seed, seed.Customers[0], (seed.PlovItemId, 1));
        _clock.Now = seed.DeadlineAt.AddSeconds(1);

        var changed = await ChangeAsync(seed, placed.Order!.Id, (seed.PlovItemId, 2));

        Assert.Equal(OrderError.DeadlinePassed, changed.Error);
        Assert.Equal(1, await SoldAsync(seed, seed.PlovItemId));
    }

    [Fact]
    public async Task Change_CancelledOrder_IsRejected()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        var placed = await PlaceAsync(seed, seed.Customers[0], (seed.PlovItemId, 1));
        await CancelAsync(seed, placed.Order!.Id);

        var changed = await ChangeAsync(seed, placed.Order.Id, (seed.PlovItemId, 2));

        Assert.Equal(OrderError.OrderNotEditable, changed.Error);
        Assert.Equal(0, await SoldAsync(seed, seed.PlovItemId));
    }

    // ---- Cancel ----

    [Fact]
    public async Task Cancel_ReleasesPortions()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        var placed = await PlaceAsync(seed, seed.Customers[0], (seed.PlovItemId, 2), (seed.SaladItemId, 1));

        var cancelled = await CancelAsync(seed, placed.Order!.Id);

        Assert.Null(cancelled.Error);
        Assert.Equal(OrderStatus.Cancelled, cancelled.Order!.Status);
        Assert.Equal(0, await SoldAsync(seed, seed.PlovItemId));
        Assert.Equal(0, await SoldAsync(seed, seed.SaladItemId));
    }

    [Fact]
    public async Task Cancel_Twice_ReleasesOnce()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        var first = await PlaceAsync(seed, seed.Customers[0], (seed.PlovItemId, 2));
        await CancelAsync(seed, first.Order!.Id);

        var again = await CancelAsync(seed, first.Order.Id);

        Assert.Null(again.Error);
        Assert.Equal(0, await SoldAsync(seed, seed.PlovItemId));
    }

    [Fact]
    public async Task Cancel_AfterDeadline_IsRejected()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        var placed = await PlaceAsync(seed, seed.Customers[0], (seed.PlovItemId, 1));
        _clock.Now = seed.DeadlineAt;

        var cancelled = await CancelAsync(seed, placed.Order!.Id);

        Assert.Equal(OrderError.DeadlinePassed, cancelled.Error);
        Assert.Equal(1, await SoldAsync(seed, seed.PlovItemId));
    }

    // ---- Tenancy ----

    [Fact]
    public async Task OtherCook_CannotOrderFromOrTouchThisCooksMenu()
    {
        var a = await OrderSeed.CreateAsync(fixture, Ct);
        var b = await OrderSeed.CreateAsync(fixture, Ct);
        var placed = await PlaceAsync(a, a.Customers[0], (a.PlovItemId, 1));

        await using var db = fixture.CreateContext(b.CookId);
        var service = new OrderService(db, _clock);
        var onMenu = await service.PlaceAsync(Request(a, a.Customers[0], Guid.NewGuid(), OrderPaymentMethod.Cash, [(a.PlovItemId, 1)]), Ct);
        var change = await service.ChangeAsync(placed.Order!.Id, Change(a, (a.PlovItemId, 2)), Ct);
        var cancel = await service.CancelAsync(placed.Order.Id, Ct);

        Assert.Equal(OrderError.MenuNotFound, onMenu.Error);
        Assert.Equal(OrderError.OrderNotFound, change.Error);
        Assert.Equal(OrderError.OrderNotFound, cancel.Error);
        Assert.Equal(1, await SoldAsync(a, a.PlovItemId));
    }

    [Fact]
    public async Task Place_CustomerOfAnotherCook_IsRejected()
    {
        var a = await OrderSeed.CreateAsync(fixture, Ct);
        var b = await OrderSeed.CreateAsync(fixture, Ct);

        var result = await PlaceAsync(a, b.Customers[0], (a.PlovItemId, 1));

        Assert.Equal(OrderError.CustomerNotFound, result.Error);
    }

    // ---- helpers ----

    private Task<OrderResult> PlaceAsync(OrderSeed seed, long customer, params (long Item, int Qty)[] lines) =>
        PlaceAsync(seed, customer, Guid.NewGuid(), OrderPaymentMethod.Cash, lines);

    private Task<OrderResult> PlaceAsync(OrderSeed seed, long customer, Guid requestId, params (long Item, int Qty)[] lines) =>
        PlaceAsync(seed, customer, requestId, OrderPaymentMethod.Cash, lines);

    private Task<OrderResult> PlaceAsync(
        OrderSeed seed, long customer, OrderPaymentMethod payment, params (long Item, int Qty)[] lines) =>
        PlaceAsync(seed, customer, Guid.NewGuid(), payment, lines);

    private async Task<OrderResult> PlaceAsync(
        OrderSeed seed, long customer, Guid requestId, OrderPaymentMethod payment, (long Item, int Qty)[] lines)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        return await new OrderService(db, _clock).PlaceAsync(Request(seed, customer, requestId, payment, lines), Ct);
    }

    private async Task<OrderResult> ChangeAsync(OrderSeed seed, long orderId, params (long Item, int Qty)[] lines)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        return await new OrderService(db, _clock).ChangeAsync(orderId, Change(seed, lines), Ct);
    }

    private async Task<OrderResult> ChangeAsync(OrderSeed seed, long orderId, OrderPaymentMethod payment, params (long Item, int Qty)[] lines)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        return await new OrderService(db, _clock).ChangeAsync(
            orderId, new ChangeOrderRequest(seed.AddressId, Lines(lines), payment, Comment: null), Ct);
    }

    /// <summary>An order of the seed's first customer on another (earlier) menu of the cook; returns its id.</summary>
    private async Task<long> OtherMenuOrderAsync(OrderSeed seed, OrderPaymentMethod payment, OrderStatus status, long total)
    {
        await using var db = fixture.CreateContext(cookId: null);
        var menu = new DailyMenu { CookId = seed.CookId, Date = new DateOnly(2026, 12, 2), DeadlineAt = OrderSeed.Now.AddDays(-1), Status = MenuStatus.Closed };
        db.DailyMenus.Add(menu);
        await db.SaveChangesAsync(Ct);
        var order = new Order
        {
            CookId = seed.CookId, MenuId = menu.Id, CookCustomerId = seed.Customers[0], AddressId = seed.AddressId, Status = status,
            Subtotal = total, Total = total, PaymentMethod = payment, CreatedBy = seed.OwnerUserId, ClientRequestId = Guid.NewGuid(),
        };
        db.Orders.Add(order);
        await db.SaveChangesAsync(Ct);
        return order.Id;
    }

    private async Task<OrderResult> CancelAsync(OrderSeed seed, long orderId)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        return await new OrderService(db, _clock).CancelAsync(orderId, Ct);
    }

    private static PlaceOrderRequest Request(
        OrderSeed seed, long customer, Guid requestId, OrderPaymentMethod payment, (long Item, int Qty)[] lines) =>
        new(requestId, seed.MenuId, customer, seed.AddressId, Lines(lines), payment, Comment: null, CreatedBy: seed.OwnerUserId);

    private static ChangeOrderRequest Change(OrderSeed seed, params (long Item, int Qty)[] lines) =>
        new(seed.AddressId, Lines(lines), OrderPaymentMethod.Cash, Comment: null);

    private static List<OrderLine> Lines((long Item, int Qty)[] lines) =>
        [.. lines.Select(line => new OrderLine(line.Item, line.Qty))];

    private async Task<int> SoldAsync(OrderSeed seed, long menuItemId)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        return await db.DailyMenuItems.Where(item => item.Id == menuItemId).Select(item => item.SoldCount).SingleAsync(Ct);
    }

    private async Task<int> OrderCountAsync(OrderSeed seed)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        return await db.Orders.CountAsync(order => order.MenuId == seed.MenuId && order.Status != OrderStatus.Cancelled, Ct);
    }
}
