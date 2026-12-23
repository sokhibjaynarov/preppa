using Microsoft.EntityFrameworkCore;
using Preppa.Domain.Cooks;
using Preppa.Domain.Delivery;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;
using Preppa.Infrastructure.Orders;

namespace Preppa.Infrastructure.Tests.Orders;

/// <summary>
/// 19-qadam "Yetkazish shartlari": the order's delivery fee comes from the cook's terms (the same for every address),
/// is computed on the server and frozen on the order; pickup orders have no address and no fee; taxi orders carry no
/// fee (the customer pays the driver).
/// </summary>
public sealed class OrderServiceDeliveryTests(PostgresFixture fixture)
{
    // The seed's kitchen; the personal address (41.2995, 69.2401) is 3.6 km away in a straight line.
    private const double KitchenLat = 41.3111;
    private const double KitchenLng = 69.2797;

    private readonly TestClock _clock = new(OrderSeed.Now);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly IReadOnlySet<long> NoGroup = new HashSet<long>();

    [Fact]
    public async Task Distance_FeeFromTheStraightLineKm_RoundedTo100_SharedAndPersonalAlike()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, customers: 2);
        await SetTermsAsync(seed, Distance);
        var home = await OrderSeed.AddPersonalAddressAsync(fixture, seed.CookId, seed.Customers[0], Ct);

        var personal = await CustomerPlaceAsync(seed, 0, home);
        Assert.Null(personal.Error);
        Assert.Equal((OrderFulfillment.Delivery, 3.6m, 17_200L, 30_000L + 17_200), (personal.Order!.Fulfillment, personal.Order.DeliveryKm, personal.Order.DeliveryFee, personal.Order.Total));

        // The shared address (41.3111, 69.2797) is the kitchen itself: 0 km, the base fee only. No address has a fee of its own.
        var shared = await CustomerPlaceAsync(seed, 1, seed.AddressId);
        Assert.Equal((0m, 10_000L), (shared.Order!.DeliveryKm, shared.Order.DeliveryFee));
    }

    [Fact]
    public async Task Distance_PastTheRadius_IsRefused()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        await SetTermsAsync(seed, terms => { Distance(terms); terms.MaxRadiusKm = 3m; });
        var home = await OrderSeed.AddPersonalAddressAsync(fixture, seed.CookId, seed.Customers[0], Ct);

        Assert.Equal(OrderError.OutsideRadius, (await CustomerPlaceAsync(seed, 0, home)).Error);
    }

    [Fact]
    public async Task FreeCondition_Portions_MakesItFree()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        await SetTermsAsync(seed, terms => { Distance(terms); terms.FreeFromPortions = 2; });
        var home = await OrderSeed.AddPersonalAddressAsync(fixture, seed.CookId, seed.Customers[0], Ct);

        var two = await CustomerPlaceAsync(seed, 0, home, lines: [(seed.PlovItemId, 1), (seed.SaladItemId, 1)]);
        Assert.Equal((0L, 42_000L), (two.Order!.DeliveryFee, two.Order.Total));
    }

    [Fact]
    public async Task Pickup_NoAddress_NoFee_TheSnapshotIsThePickupPlace()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        await SetTermsAsync(seed, terms => { terms.PickupEnabled = true; terms.PickupText = "Amir Temur 12"; terms.PickupLandmark = "Yashil darvoza"; });

        var result = await CustomerPlaceAsync(seed, 0, addressId: null, pickup: true);

        Assert.Null(result.Error);
        Assert.Equal((OrderFulfillment.Pickup, (long?)null, 0L, 30_000L), (result.Order!.Fulfillment, result.Order.AddressId, result.Order.DeliveryFee, result.Order.Total));
        var snapshot = AddressSnapshot.Parse(result.Order.AddressSnapshot);
        Assert.Equal(("Amir Temur 12", "Yashil darvoza", AddressKind.Shared), (snapshot.Name, snapshot.Landmark, snapshot.Kind));
    }

    [Fact]
    public async Task Pickup_WhenTheCookHasNone_IsRefused_DeliveryWithoutAnAddressToo()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);

        Assert.Equal(OrderError.PickupUnavailable, (await CustomerPlaceAsync(seed, 0, addressId: null, pickup: true)).Error);
        Assert.Equal(OrderError.AddressRequired, (await CustomerPlaceAsync(seed, 0, addressId: null)).Error);
    }

    [Fact]
    public async Task Taxi_TheCustomerPaysTheDriver_NothingInTheTotal()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        await SetTermsAsync(seed, terms => terms.Mode = DeliveryMode.Taxi);

        var result = await CustomerPlaceAsync(seed, 0, seed.AddressId);

        Assert.Equal((OrderFulfillment.Taxi, true, 0L, 30_000L), (result.Order!.Fulfillment, result.Order.CustomerPaysDriver, result.Order.DeliveryFee, result.Order.Total));
    }

    [Fact]
    public async Task Taxi_FreeConditionMet_TheCookPays()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        await SetTermsAsync(seed, terms => { terms.Mode = DeliveryMode.Taxi; terms.FreeFromSubtotal = 30_000; });

        var result = await CustomerPlaceAsync(seed, 0, seed.AddressId);

        Assert.Equal((OrderFulfillment.Taxi, false, 0L), (result.Order!.Fulfillment, result.Order.CustomerPaysDriver, result.Order.DeliveryFee));
    }

    [Fact]
    public async Task FeeIsFrozen_UntilTheAddressTheTypeOrTheLinesChange()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        await SetTermsAsync(seed, terms => { terms.PickupEnabled = true; terms.PickupText = "Amir Temur 12"; });
        var placed = await CustomerPlaceAsync(seed, 0, seed.AddressId);
        var orderId = placed.Order!.Id;
        Assert.Equal(5_000, placed.Order.DeliveryFee);

        await SetTermsAsync(seed, terms => terms.FixedFee = 9_000);

        // Only the comment changes: the fee stays.
        var comment = await CustomerChangeAsync(seed, orderId, seed.AddressId, comment: "Eshik oldida", lines: [(seed.PlovItemId, 1)]);
        Assert.Equal(5_000, comment.Order!.DeliveryFee);

        // The lines change: today's terms (19-qadam, savol 1).
        var more = await CustomerChangeAsync(seed, orderId, seed.AddressId, lines: [(seed.PlovItemId, 2)]);
        Assert.Equal((9_000L, 69_000L), (more.Order!.DeliveryFee, more.Order.Total));

        // To pickup: no address, no fee; back to delivery: the address and the fee again.
        var pickup = await CustomerChangeAsync(seed, orderId, addressId: null, pickup: true, lines: [(seed.PlovItemId, 2)]);
        Assert.Equal((OrderFulfillment.Pickup, (long?)null, 0L, 60_000L), (pickup.Order!.Fulfillment, pickup.Order.AddressId, pickup.Order.DeliveryFee, pickup.Order.Total));
        var back = await CustomerChangeAsync(seed, orderId, seed.AddressId, lines: [(seed.PlovItemId, 2)]);
        Assert.Equal((OrderFulfillment.Delivery, (long?)seed.AddressId, 9_000L), (back.Order!.Fulfillment, back.Order.AddressId, back.Order.DeliveryFee));
        Assert.Equal("IT Park", AddressSnapshot.Parse(back.Order.AddressSnapshot).Name);
    }

    [Fact]
    public async Task AfterTheClose_TheTypeIsLocked_AndTheFeeStays()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        await SetTermsAsync(seed, terms => { terms.PickupEnabled = true; terms.PickupText = "Amir Temur 12"; });
        var placed = await CustomerPlaceAsync(seed, 0, seed.AddressId);
        await using (var db = fixture.CreateContext(seed.CookId))
        {
            await db.DailyMenus.Where(menu => menu.Id == seed.MenuId).ExecuteUpdateAsync(set => set.SetProperty(menu => menu.Status, MenuStatus.Closed), Ct);
        }

        await SetTermsAsync(seed, terms => terms.FixedFee = 9_000);

        Assert.Equal(OrderError.OrderFulfillmentLocked, (await CookChangeAsync(seed, placed.Order!.Id, addressId: null, pickup: true, lines: [(seed.PlovItemId, 1)])).Error);
        var grown = await CookChangeAsync(seed, placed.Order.Id, seed.AddressId, lines: [(seed.PlovItemId, 2)]);
        Assert.Null(grown.Error);
        Assert.Equal((5_000L, 65_000L), (grown.Order!.DeliveryFee, grown.Order.Total));
    }

    [Fact]
    public async Task Cook_DistanceToAnAddressWithoutAPoint_NeedsTheFeeTyped()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        await SetTermsAsync(seed, Distance);
        var typed = await OrderSeed.AddPersonalAddressAsync(fixture, seed.CookId, seed.Customers[0], Ct, withPoint: false);

        Assert.Equal(OrderError.DeliveryPointRequired, (await CookPlaceAsync(seed, typed, manualFee: null)).Error);
        var result = await CookPlaceAsync(seed, typed, manualFee: 12_000);
        Assert.Null(result.Error);
        Assert.Equal((12_000L, (decimal?)null), (result.Order!.DeliveryFee, result.Order.DeliveryKm));
    }

    /// <summary>The cook corrects only the typed fee: it is saved, and the total with it.</summary>
    [Fact]
    public async Task TypedFee_CorrectedAlone_IsSaved()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        await SetTermsAsync(seed, Distance);
        var typed = await OrderSeed.AddPersonalAddressAsync(fixture, seed.CookId, seed.Customers[0], Ct, withPoint: false);
        var placed = await CookPlaceAsync(seed, typed, manualFee: 1_500);
        Assert.Equal((1_500L, 31_500L), (placed.Order!.DeliveryFee, placed.Order.Total));

        var corrected = await CookChangeAsync(seed, placed.Order.Id, typed, lines: [(seed.PlovItemId, 1)], manualFee: 15_000);

        Assert.Null(corrected.Error);
        Assert.Equal((15_000L, 45_000L), (corrected.Order!.DeliveryFee, corrected.Order.Total));
        Assert.Equal((OrderFulfillment.Delivery, (long?)typed), (corrected.Order.Fulfillment, corrected.Order.AddressId));
    }

    /// <summary>
    /// A typed fee counts only where the fee is typed at all (distance terms, no map point). Everywhere else, and when the
    /// typed fee is the one the order has, the frozen fee stays whatever the terms say today.
    /// </summary>
    [Fact]
    public async Task TypedFee_ThatDoesNotCount_OrDidNotChange_LeavesTheFrozenFee()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        var shared = await CookPlaceAsync(seed, seed.AddressId, manualFee: null);
        Assert.Equal(5_000, shared.Order!.DeliveryFee);

        // Fixed terms: the fee is the cook's fixed one, a typed fee is ignored and today's terms are not taken either.
        await SetTermsAsync(seed, terms => terms.FixedFee = 9_000);
        var fixedTerms = await CookChangeAsync(seed, shared.Order.Id, seed.AddressId, lines: [(seed.PlovItemId, 1)], manualFee: 1_000);
        Assert.Equal((5_000L, 35_000L), (fixedTerms.Order!.DeliveryFee, fixedTerms.Order.Total));

        // Distance terms and an address with a point: the fee comes from the distance, not from the keyboard.
        await SetTermsAsync(seed, Distance);
        var withPoint = await CookChangeAsync(seed, shared.Order.Id, seed.AddressId, lines: [(seed.PlovItemId, 1)], manualFee: 1_000);
        Assert.Equal((5_000L, 35_000L), (withPoint.Order!.DeliveryFee, withPoint.Order.Total));

        // No point: the form sends the order's own fee back when nobody touched it.
        var typed = await OrderSeed.AddPersonalAddressAsync(fixture, seed.CookId, seed.Customers[0], Ct, withPoint: false);
        var moved = await CookChangeAsync(seed, shared.Order.Id, typed, lines: [(seed.PlovItemId, 1)], manualFee: 1_500);
        Assert.Equal((1_500L, 31_500L), (moved.Order!.DeliveryFee, moved.Order.Total));
        var untouched = await CookChangeAsync(seed, shared.Order.Id, typed, lines: [(seed.PlovItemId, 1)], manualFee: 1_500);
        Assert.Equal((1_500L, 31_500L), (untouched.Order!.DeliveryFee, untouched.Order.Total));
        var noFeeSent = await CookChangeAsync(seed, shared.Order.Id, typed, lines: [(seed.PlovItemId, 2)]);
        Assert.Equal((1_500L, 61_500L), (noFeeSent.Order!.DeliveryFee, noFeeSent.Order.Total));
    }

    /// <summary>After the close the fee is final: a typed one changes nothing.</summary>
    [Fact]
    public async Task TypedFee_AfterTheClose_IsIgnored()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        await SetTermsAsync(seed, Distance);
        var typed = await OrderSeed.AddPersonalAddressAsync(fixture, seed.CookId, seed.Customers[0], Ct, withPoint: false);
        var placed = await CookPlaceAsync(seed, typed, manualFee: 1_500);
        await using (var db = fixture.CreateContext(seed.CookId))
        {
            await db.DailyMenus.Where(menu => menu.Id == seed.MenuId).ExecuteUpdateAsync(set => set.SetProperty(menu => menu.Status, MenuStatus.Closed), Ct);
        }

        var changed = await CookChangeAsync(seed, placed.Order!.Id, typed, lines: [(seed.PlovItemId, 1)], manualFee: 15_000);

        Assert.Null(changed.Error);
        Assert.Equal((1_500L, 31_500L), (changed.Order!.DeliveryFee, changed.Order.Total));
    }

    [Fact]
    public async Task NoTermsRow_IsAFixedZeroFee()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        await using (var db = fixture.CreateContext(seed.CookId))
        {
            await db.DeliveryTerms.ExecuteDeleteAsync(Ct);
        }

        Assert.Equal(0, (await CustomerPlaceAsync(seed, 0, seed.AddressId)).Order!.DeliveryFee);
    }

    [Fact]
    public async Task Reports_PickupOrders_AreARowOfTheirOwn_AndTheAddressRowsStillAddUpToSales()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, customers: 2);
        await SetTermsAsync(seed, terms => { terms.PickupEnabled = true; terms.PickupText = "Amir Temur 12"; });
        Assert.Null((await CustomerPlaceAsync(seed, 0, seed.AddressId)).Error);
        Assert.Null((await CustomerPlaceAsync(seed, 1, addressId: null, pickup: true)).Error);

        await using var db = fixture.CreateContext(seed.CookId);
        var day = new DateOnly(2026, 12, 3);
        var rows = await new Preppa.Infrastructure.Reports.CookReports(db).AddressesAsync(new Preppa.Domain.Analytics.ReportRange(day, day), Ct);

        Assert.Equal(
            [("IT Park", false, 1L, 35_000L), ((string?)null, true, 1L, 30_000L)],
            rows.Select(row => (row.Name, row.Pickup, row.Orders, row.Total)).ToArray());
    }

    /// <summary>The cook changed the terms after the customer's cart was drawn: the customer agrees to the new cost first.</summary>
    [Fact]
    public async Task Place_AtAnotherCostThanTheCustomerSaw_IsRefused_NamesTheCost_AndTakesNothing()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        await SetTermsAsync(seed, terms => terms.FixedFee = 8_000);

        var refused = await CustomerPlaceAsync(seed, 0, seed.AddressId, expected: new OrderCost(35_000, CustomerPaysDriver: false));

        Assert.Equal((OrderError.CostChanged, new OrderCost(38_000, false)), (refused.Error, refused.Cost));
        await using (var db = fixture.CreateContext(seed.CookId))
        {
            Assert.False(await db.Orders.AnyAsync(Ct));
            Assert.Equal(0, await db.DailyMenuItems.Where(item => item.Id == seed.PlovItemId).Select(item => item.SoldCount).SingleAsync(Ct));
        }

        var agreed = await CustomerPlaceAsync(seed, 0, seed.AddressId, expected: refused.Cost);
        Assert.Equal((null, 38_000L), (agreed.Error, agreed.Order!.Total));
    }

    /// <summary>Free before, by taxi now: the total is the same, but the customer would pay the driver.</summary>
    [Fact]
    public async Task Place_ThatWouldMakeTheCustomerPayTheDriver_IsRefused_ThoughTheTotalIsTheSame()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        await SetTermsAsync(seed, terms => terms.Mode = DeliveryMode.Taxi);

        var refused = await CustomerPlaceAsync(seed, 0, seed.AddressId, expected: new OrderCost(30_000, CustomerPaysDriver: false));

        Assert.Equal((OrderError.CostChanged, new OrderCost(30_000, true)), (refused.Error, refused.Cost));
    }

    /// <summary>The answer to a repeated request is the order it placed, whatever the terms are by now.</summary>
    [Fact]
    public async Task Place_Repeated_AfterTheTermsChanged_ReturnsItsOrder()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        var (id, expected) = (Guid.NewGuid(), new OrderCost(35_000, CustomerPaysDriver: false));
        var first = await CustomerPlaceAsync(seed, 0, seed.AddressId, expected: expected, clientRequestId: id);
        await SetTermsAsync(seed, terms => terms.FixedFee = 8_000);

        var repeat = await CustomerPlaceAsync(seed, 0, seed.AddressId, expected: expected, clientRequestId: id);

        Assert.Equal((null, first.Order!.Id, 35_000L), (repeat.Error, repeat.Order!.Id, repeat.Order.Total));
    }

    /// <summary>An edit that keeps the lines and the address keeps the fee, so it costs what it did; one that does not is priced anew.</summary>
    [Fact]
    public async Task Change_AtAnotherCostThanTheCustomerSaw_IsRefused_AndChangesNothing()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        var placed = await CustomerPlaceAsync(seed, 0, seed.AddressId);
        await SetTermsAsync(seed, terms => terms.FixedFee = 8_000);

        var comment = await CustomerChangeAsync(
            seed, placed.Order!.Id, seed.AddressId, [(seed.PlovItemId, 1)], comment: "Tezroq", expected: new OrderCost(35_000, false));
        var refused = await CustomerChangeAsync(
            seed, placed.Order.Id, seed.AddressId, [(seed.PlovItemId, 2)], expected: new OrderCost(65_000, false));

        Assert.Equal((null, 35_000L), (comment.Error, comment.Order!.Total));
        Assert.Equal((OrderError.CostChanged, new OrderCost(68_000, false)), (refused.Error, refused.Cost));
        await using (var db = fixture.CreateContext(seed.CookId))
        {
            var kept = await db.Orders.AsNoTracking().SingleAsync(Ct);
            Assert.Equal((35_000L, 5_000L, "Tezroq"), (kept.Total, kept.DeliveryFee, kept.Comment));
            Assert.Equal(1, await db.DailyMenuItems.Where(item => item.Id == seed.PlovItemId).Select(item => item.SoldCount).SingleAsync(Ct));
        }

        var agreed = await CustomerChangeAsync(seed, placed.Order.Id, seed.AddressId, [(seed.PlovItemId, 2)], expected: refused.Cost);
        Assert.Equal((null, 68_000L), (agreed.Error, agreed.Order!.Total));
    }

    private static void Distance(DeliveryTerms terms)
    {
        terms.Mode = DeliveryMode.Distance;
        terms.BaseFee = 10_000;
        terms.PerKmFee = 2_000;
        terms.KitchenLat = KitchenLat;
        terms.KitchenLng = KitchenLng;
    }

    private Task SetTermsAsync(OrderSeed seed, Action<DeliveryTerms> change) => OrderSeed.SetTermsAsync(fixture, seed.CookId, change, Ct);

    private async Task<OrderResult> CustomerPlaceAsync(
        OrderSeed seed, int customer, long? addressId, bool pickup = false, (long Item, int Qty)[]? lines = null,
        OrderCost? expected = null, Guid? clientRequestId = null)
    {
        await using var db = fixture.CreateCustomerContext(seed.CookId, seed.CustomerUserIds[customer]);
        return await new OrderPlacement(db, _clock).PlaceAsync(
            new PlaceOrderRequest(
                clientRequestId ?? Guid.NewGuid(), seed.MenuId, seed.Customers[customer], addressId,
                [.. (lines ?? [(seed.PlovItemId, 1)]).Select(line => new OrderLine(line.Item, line.Qty))],
                OrderPaymentMethod.Cash, Comment: null, CreatedBy: seed.CustomerUserIds[customer])
            {
                AllowedSharedAddressIds = NoGroup,
                Pickup = pickup,
                Expected = expected,
            },
            Ct);
    }

    private async Task<OrderResult> CookPlaceAsync(OrderSeed seed, long addressId, long? manualFee)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        return await new OrderPlacement(db, _clock).PlaceAsync(
            new PlaceOrderRequest(
                Guid.NewGuid(), seed.MenuId, seed.Customers[0], addressId, [new OrderLine(seed.PlovItemId, 1)],
                OrderPaymentMethod.Cash, Comment: null, CreatedBy: seed.OwnerUserId)
            {
                ManualDeliveryFee = manualFee,
            },
            Ct);
    }

    private async Task<OrderResult> CustomerChangeAsync(
        OrderSeed seed, long orderId, long? addressId, (long Item, int Qty)[] lines, bool pickup = false, string? comment = null, OrderCost? expected = null)
    {
        await using var db = fixture.CreateCustomerContext(seed.CookId, seed.CustomerUserIds[0]);
        return await new OrderChanges(db, _clock).ChangeAsync(
            orderId,
            new ChangeOrderRequest(addressId, [.. lines.Select(line => new OrderLine(line.Item, line.Qty))], OrderPaymentMethod.Cash, comment)
            {
                AllowedSharedAddressIds = NoGroup,
                Pickup = pickup,
                Expected = expected,
            },
            Ct);
    }

    private async Task<OrderResult> CookChangeAsync(
        OrderSeed seed, long orderId, long? addressId, (long Item, int Qty)[] lines, bool pickup = false, long? manualFee = null)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        return await new OrderChanges(db, _clock).ChangeAsync(
            orderId,
            new ChangeOrderRequest(addressId, [.. lines.Select(line => new OrderLine(line.Item, line.Qty))], OrderPaymentMethod.Cash, Comment: null)
            {
                Pickup = pickup,
                ManualDeliveryFee = manualFee,
            },
            Ct,
            allowClosedMenu: true,
            actorUserId: seed.OwnerUserId);
    }
}
