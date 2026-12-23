using Microsoft.EntityFrameworkCore;
using Preppa.Domain.Delivery;
using Preppa.Domain.Finance;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;
using Preppa.Infrastructure.Orders;

namespace Preppa.Infrastructure.Tests.Orders;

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

    /// <summary>A double tap on the last portion: the repeat waited for the portion its own order had just taken.</summary>
    [Fact]
    public async Task Place_RepeatWaitingForThePortionItsOwnOrderTook_ReturnsThatOrder_NotSoldOut()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: 1);
        var requestId = Guid.NewGuid();

        var (first, repeat) = await RaceForTheLastPortionAsync(seed, (seed.Customers[0], requestId), (seed.Customers[0], requestId));

        Assert.True(first.Created);
        Assert.Null(repeat.Error);
        Assert.False(repeat.Created);
        Assert.Equal(first.Order!.Id, repeat.Order!.Id);
        Assert.Equal((1, 1), (await OrderCountAsync(seed), await SoldAsync(seed, seed.PlovItemId)));
    }

    /// <summary>The same customer from two devices: the second learns of their own order, as it would a moment later.</summary>
    [Fact]
    public async Task Place_TheCustomersOtherOrderTookTheLastPortion_IsAlreadyOrdered_NotSoldOut()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: 1);

        var (first, other) = await RaceForTheLastPortionAsync(seed, (seed.Customers[0], Guid.NewGuid()), (seed.Customers[0], Guid.NewGuid()));

        Assert.Equal(OrderError.AlreadyOrdered, other.Error);
        Assert.Equal(first.Order!.Id, other.ExistingOrderId);
        Assert.Equal((1, 1), (await OrderCountAsync(seed), await SoldAsync(seed, seed.PlovItemId)));
    }

    [Fact]
    public async Task Place_AnotherCustomerTookTheLastPortion_IsSoldOut()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: 1, customers: 2);

        var (first, other) = await RaceForTheLastPortionAsync(seed, (seed.Customers[0], Guid.NewGuid()), (seed.Customers[1], Guid.NewGuid()));

        Assert.True(first.Created);
        Assert.Equal(OrderError.SoldOut, other.Error);
        Assert.Equal([seed.PlovItemId], other.SoldOutMenuItemIds);
        Assert.Equal((1, 1), (await OrderCountAsync(seed), await SoldAsync(seed, seed.PlovItemId)));
    }

    // ---- The same client_request_id with another content is not a repeat (the cart changed after a lost answer) ----

    [Theory]
    [InlineData("quantity")]
    [InlineData("another dish")]
    [InlineData("payment")]
    [InlineData("comment")]
    [InlineData("no comment")]
    [InlineData("address")]
    [InlineData("pickup")]
    [InlineData("customer")]
    public async Task Place_SameClientRequestIdWithAnotherContent_NamesTheStoredOrder_AndChangesNothing(string changed)
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, customers: 2);
        await OrderSeed.SetTermsAsync(fixture, seed.CookId, terms => (terms.PickupEnabled, terms.PickupText) = (true, "Chorsu"), Ct);
        var bank = await OrderSeed.AddSharedAddressAsync(fixture, seed.CookId, Ct);
        var sent = Commented(seed, "Achchiq bo'lmasin", (seed.PlovItemId, 2));
        var first = await PlaceAsync(seed, sent);

        var again = await PlaceAsync(seed, changed switch
        {
            "quantity" => sent with { Lines = Lines([(seed.PlovItemId, 3)]) },
            "another dish" => sent with { Lines = Lines([(seed.PlovItemId, 2), (seed.SaladItemId, 1)]) },
            "payment" => sent with { PaymentMethod = OrderPaymentMethod.Card },
            "comment" => sent with { Comment = "Achchiq bo'lsin" },
            "no comment" => sent with { Comment = null },
            "address" => sent with { AddressId = bank },
            "pickup" => sent with { AddressId = null, Pickup = true },
            "customer" => sent with { CookCustomerId = seed.Customers[1] },
            _ => throw new ArgumentOutOfRangeException(nameof(changed), changed, null),
        });

        Assert.True(first.Created);
        Assert.Equal(OrderError.AlreadyOrdered, again.Error);
        Assert.Equal(first.Order!.Id, again.ExistingOrderId);
        Assert.Null(again.Order);
        Assert.Equal((1, 2, 0), (await OrderCountAsync(seed), await SoldAsync(seed, seed.PlovItemId), await SoldAsync(seed, seed.SaladItemId)));
    }

    /// <summary>Compared as stored: the comment on one line, the lines in any order.</summary>
    [Fact]
    public async Task Place_SameClientRequestId_TheSameContentWrittenAnotherWay_IsARepeat()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        var sent = Commented(seed, " Achchiq\nbo'lmasin ", (seed.PlovItemId, 2), (seed.SaladItemId, 1));
        var first = await PlaceAsync(seed, sent);

        var again = await PlaceAsync(seed, sent with { Comment = "Achchiq bo'lmasin", Lines = Lines([(seed.SaladItemId, 1), (seed.PlovItemId, 2)]) });

        Assert.Null(again.Error);
        Assert.False(again.Created);
        Assert.Equal(first.Order!.Id, again.Order!.Id);
    }

    /// <summary>A pickup order has no address: one sent along with it is ignored, the first time and the second.</summary>
    [Fact]
    public async Task Place_SameClientRequestId_PickupWithAnAddressSentAlong_IsARepeat()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        await OrderSeed.SetTermsAsync(fixture, seed.CookId, terms => (terms.PickupEnabled, terms.PickupText) = (true, "Chorsu"), Ct);
        var sent = Commented(seed, null, (seed.PlovItemId, 1)) with { AddressId = null, Pickup = true };
        var first = await PlaceAsync(seed, sent);

        var again = await PlaceAsync(seed, sent with { AddressId = seed.AddressId });

        Assert.Null(again.Error);
        Assert.Equal(first.Order!.Id, again.Order!.Id);
    }

    /// <summary>The fee the cook types for an address without a map point is part of the order too.</summary>
    [Fact]
    public async Task Place_SameClientRequestIdWithAnotherTypedFee_NamesTheStoredOrder()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        await OrderSeed.SetTermsAsync(
            fixture,
            seed.CookId,
            terms => (terms.Mode, terms.BaseFee, terms.PerKmFee, terms.KitchenLat, terms.KitchenLng) = (DeliveryMode.Distance, 5_000, 1_000, 41.3111, 69.2797),
            Ct);
        var home = await OrderSeed.AddPersonalAddressAsync(fixture, seed.CookId, seed.Customers[0], Ct, withPoint: false);
        var sent = Commented(seed, null, (seed.PlovItemId, 1)) with { AddressId = home, ManualDeliveryFee = 8_000 };
        var first = await PlaceAsync(seed, sent);

        var repeat = await PlaceAsync(seed, sent);
        var other = await PlaceAsync(seed, sent with { ManualDeliveryFee = 12_000 });

        Assert.Equal((null, first.Order!.Id), (repeat.Error, repeat.Order!.Id));
        Assert.Equal((OrderError.AlreadyOrdered, first.Order.Id), (other.Error, other.ExistingOrderId));
    }

    /// <summary>The second request came while the first was still being saved, and met it at the insert.</summary>
    [Fact]
    public async Task Place_AnotherContentUnderTheSameId_InParallel_NamesTheOrderThatWon()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        var sent = Commented(seed, null, (seed.PlovItemId, 1));

        var (first, other) = await RaceAsync(seed, sent, sent with { Lines = Lines([(seed.SaladItemId, 1)]) });

        Assert.True(first.Created);
        Assert.Equal((OrderError.AlreadyOrdered, first.Order!.Id), (other.Error, other.ExistingOrderId));
        Assert.Equal((1, 1, 0), (await OrderCountAsync(seed), await SoldAsync(seed, seed.PlovItemId), await SoldAsync(seed, seed.SaladItemId)));
    }

    /// <summary>The same at the insert for a real repeat: the order that won.</summary>
    [Fact]
    public async Task Place_TheSameContentUnderTheSameId_InParallel_ReturnsTheOrderThatWon()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        var sent = Commented(seed, null, (seed.PlovItemId, 1));

        var (first, repeat) = await RaceAsync(seed, sent, sent);

        Assert.Equal((null, first.Order!.Id, false), (repeat.Error, repeat.Order!.Id, repeat.Created));
        Assert.Equal((1, 1), (await OrderCountAsync(seed), await SoldAsync(seed, seed.PlovItemId)));
    }

    /// <summary>The second request waited for the portion the first one took: its answer is the same as a moment later.</summary>
    [Fact]
    public async Task Place_AnotherContentUnderTheSameId_WaitingForThePortion_NamesTheOrderThatTookIt_NotSoldOut()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: 1);
        var sent = Commented(seed, null, (seed.PlovItemId, 1));

        var (first, other) = await RaceAsync(seed, sent, sent with { Comment = "Tezroq" });

        Assert.Equal((OrderError.AlreadyOrdered, first.Order!.Id), (other.Error, other.ExistingOrderId));
        Assert.Equal((1, 1), (await OrderCountAsync(seed), await SoldAsync(seed, seed.PlovItemId)));
    }

    /// <summary>
    /// Cancelled since: the id has no order any more, whether the same is asked for or something else, and cannot place
    /// another one. The app sends the next try with a new id; the order the customer placed meanwhile is named instead,
    /// when there is one.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("Tezroq")]
    public async Task Place_UnderTheIdOfACancelledOrder_IsRequestIdInUse_OrNamesTheLiveOrder(string? comment)
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        var sent = Commented(seed, null, (seed.PlovItemId, 1));
        var first = await PlaceAsync(seed, sent);
        await CancelAsync(seed, first.Order!.Id);

        var alone = await PlaceAsync(seed, sent with { Comment = comment });
        var live = await PlaceAsync(seed, seed.Customers[0], (seed.SaladItemId, 1));
        var beside = await PlaceAsync(seed, sent with { Comment = comment });

        Assert.Equal((OrderError.RequestIdInUse, null), (alone.Error, alone.ExistingOrderId));
        Assert.Equal((OrderError.AlreadyOrdered, live.Order!.Id), (beside.Error, beside.ExistingOrderId));
        Assert.Equal(1, await OrderCountAsync(seed));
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

    /// <summary>A form opened before somebody else's change: saving it would silently write over that change.</summary>
    [Fact]
    public async Task Change_WithTheVersionOfAnOlderOrder_IsOrderChanged_AndChangesNothing()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: 5);
        var placed = await PlaceAsync(seed, seed.Customers[0], (seed.PlovItemId, 1));
        var opened = await VersionAsync(seed, placed.Order!.Id);
        Assert.Null((await ChangeAsync(seed, placed.Order.Id, (seed.PlovItemId, 1), (seed.SaladItemId, 2))).Error); // the other one
        var stored = await VersionAsync(seed, placed.Order.Id);

        var late = await ChangeAsync(seed, placed.Order.Id, Change(seed, (seed.PlovItemId, 3)) with { ExpectedVersion = opened });

        Assert.Equal(OrderError.OrderChanged, late.Error);
        Assert.Equal((1, 2), (await SoldAsync(seed, seed.PlovItemId), await SoldAsync(seed, seed.SaladItemId)));
        Assert.Equal(stored, await VersionAsync(seed, placed.Order.Id));

        // Opened again: the version it has now is accepted, and the change moves it on.
        var again = await ChangeAsync(seed, placed.Order.Id, Change(seed, (seed.PlovItemId, 3)) with { ExpectedVersion = stored });
        Assert.Null(again.Error);
        Assert.NotEqual(stored, await VersionAsync(seed, placed.Order.Id));
    }

    [Fact]
    public async Task Change_TwoAtOnceFromTheSameVersion_OnePasses_TheOtherIsOrderChanged()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        var placed = await PlaceAsync(seed, seed.Customers[0], (seed.PlovItemId, 1));
        var opened = await VersionAsync(seed, placed.Order!.Id);

        var results = await Task.WhenAll(Enumerable.Range(2, 4).Select(qty => Task.Run(
            () => ChangeAsync(seed, placed.Order.Id, Change(seed, (seed.PlovItemId, qty)) with { ExpectedVersion = opened }), Ct)));

        var passed = Assert.Single(results, result => result.Error is null);
        Assert.Equal(3, results.Count(result => result.Error == OrderError.OrderChanged));
        Assert.Equal(passed.Order!.Subtotal / 30_000, await SoldAsync(seed, seed.PlovItemId));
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
        var onMenu = await new OrderPlacement(db, _clock).PlaceAsync(Request(a, a.Customers[0], Guid.NewGuid(), OrderPaymentMethod.Cash, [(a.PlovItemId, 1)]), Ct);
        var change = await new OrderChanges(db, _clock).ChangeAsync(placed.Order!.Id, Change(a, (a.PlovItemId, 2)), Ct);
        var cancel = await new OrderCancellation(db, _clock).CancelAsync(placed.Order.Id, Ct);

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
        return await new OrderPlacement(db, _clock).PlaceAsync(Request(seed, customer, requestId, payment, lines), Ct);
    }

    private async Task<OrderResult> PlaceAsync(OrderSeed seed, PlaceOrderRequest request)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        return await new OrderPlacement(db, _clock).PlaceAsync(request, Ct);
    }

    /// <summary>
    /// Two orders for the last plov: the first has taken it but not committed when the second asks, so the second's portion
    /// UPDATE waits for the first's transaction, then sees the portion gone.
    /// </summary>
    private Task<(OrderResult First, OrderResult Second)> RaceForTheLastPortionAsync(
        OrderSeed seed, (long Customer, Guid RequestId) first, (long Customer, Guid RequestId) second) =>
        RaceAsync(
            seed,
            Request(seed, first.Customer, first.RequestId, OrderPaymentMethod.Cash, [(seed.PlovItemId, 1)]),
            Request(seed, second.Customer, second.RequestId, OrderPaymentMethod.Cash, [(seed.PlovItemId, 1)]));

    /// <summary>
    /// The first order is saved but not committed when the second is sent; it commits once the second waits for it (at the
    /// portions or at the insert).
    /// </summary>
    private async Task<(OrderResult First, OrderResult Second)> RaceAsync(OrderSeed seed, PlaceOrderRequest first, PlaceOrderRequest second)
    {
        var limit = TimeSpan.FromSeconds(20);
        var taken = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var commit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var db = fixture.CreateContext(seed.CookId);
        var holding = new OrderPlacement(db, _clock).PlaceAsync(
            first,
            Ct,
            async (_, _, ct) =>
            {
                taken.SetResult(await db.Database.SqlQuery<int>($"SELECT pg_backend_pid() AS \"Value\"").SingleAsync(ct));
                await commit.Task.WaitAsync(limit, ct);
            });
        var holder = await taken.Task.WaitAsync(limit, Ct);

        var waiting = PlaceAsync(seed, second);
        await using (var probe = fixture.CreateContext(cookId: null))
        {
            var until = DateTime.UtcNow + limit;
            while (await probe.Database.SqlQuery<long>(
                $"SELECT count(*) AS \"Value\" FROM pg_stat_activity WHERE {holder} = ANY(pg_blocking_pids(pid))").SingleAsync(Ct) == 0)
            {
                Assert.False(waiting.IsCompleted, "The second order did not wait for the first.");
                Assert.True(DateTime.UtcNow < until, "The second order never met the first.");
                await Task.Delay(20, Ct);
            }
        }

        commit.SetResult();
        return (await holding, await waiting);
    }

    private Task<OrderResult> ChangeAsync(OrderSeed seed, long orderId, params (long Item, int Qty)[] lines) =>
        ChangeAsync(seed, orderId, Change(seed, lines));

    private async Task<OrderResult> ChangeAsync(OrderSeed seed, long orderId, ChangeOrderRequest request)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        return await new OrderChanges(db, _clock).ChangeAsync(orderId, request, Ct);
    }

    private async Task<OrderResult> ChangeAsync(OrderSeed seed, long orderId, OrderPaymentMethod payment, params (long Item, int Qty)[] lines)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        return await new OrderChanges(db, _clock).ChangeAsync(
            orderId, new ChangeOrderRequest(seed.AddressId, Lines(lines), payment, Comment: null), Ct);
    }

    /// <summary>An order of the seed's first customer on another (earlier) menu of the cook; returns its id.</summary>
    private async Task<OrderResult> CancelAsync(OrderSeed seed, long orderId)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        return await new OrderCancellation(db, _clock).CancelAsync(orderId, Ct);
    }

    private static PlaceOrderRequest Request(
        OrderSeed seed, long customer, Guid requestId, OrderPaymentMethod payment, (long Item, int Qty)[] lines) =>
        new(requestId, seed.MenuId, customer, seed.AddressId, Lines(lines), payment, Comment: null, CreatedBy: seed.OwnerUserId);

    /// <summary>A new request of the first customer: to the seed's address, paid in cash.</summary>
    private static PlaceOrderRequest Commented(OrderSeed seed, string? comment, params (long Item, int Qty)[] lines) =>
        Request(seed, seed.Customers[0], Guid.NewGuid(), OrderPaymentMethod.Cash, lines) with { Comment = comment };

    private static ChangeOrderRequest Change(OrderSeed seed, params (long Item, int Qty)[] lines) =>
        new(seed.AddressId, Lines(lines), OrderPaymentMethod.Cash, Comment: null);

    private static List<OrderLine> Lines((long Item, int Qty)[] lines) =>
        [.. lines.Select(line => new OrderLine(line.Item, line.Qty))];

    private async Task<string> VersionAsync(OrderSeed seed, long orderId)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        var items = await db.OrderItems.Where(item => item.OrderId == orderId).ToListAsync(Ct);
        return OrderVersion.Of(await db.Orders.SingleAsync(order => order.Id == orderId, Ct), items.Select(item => (item.MenuItemId, item.Qty)));
    }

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
