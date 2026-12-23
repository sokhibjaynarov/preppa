using Preppa.Domain.Menus;
using Preppa.Domain.Orders;

namespace Preppa.Domain.Tests.Orders;

public sealed class OrderChangeRulesTests
{
    private static Order Delivery(long fee = 1_500) => new() { Fulfillment = OrderFulfillment.Delivery, AddressId = 7, DeliveryFee = fee };

    private static OrderChange Same(long? typedFee = null, bool linesChanged = false) => new(Pickup: false, AddressId: 7, linesChanged, typedFee);

    [Theory]
    [InlineData(OrderStatus.Accepted, true, true)]
    [InlineData(OrderStatus.Preparing, false, true)]
    [InlineData(OrderStatus.OnTheWay, false, true)]
    [InlineData(OrderStatus.Delivered, false, false)]
    [InlineData(OrderStatus.Cancelled, false, false)]
    public void Editable_ByTheOrdersOwnState(OrderStatus status, bool before, bool after) =>
        Assert.Equal((before, after), (OrderChangeRules.Editable(status, afterClose: false), OrderChangeRules.Editable(status, afterClose: true)));

    [Fact]
    public void NeedsNewFee_WhenTheOrderMovesOrItsLinesChange()
    {
        Assert.False(OrderChangeRules.NeedsNewFee(Delivery(), Same(), takesTypedFee: true));
        Assert.True(OrderChangeRules.NeedsNewFee(Delivery(), Same(linesChanged: true), takesTypedFee: false));
        Assert.True(OrderChangeRules.NeedsNewFee(Delivery(), Same() with { AddressId = 8 }, takesTypedFee: false));
        Assert.True(OrderChangeRules.NeedsNewFee(Delivery(), Same() with { Pickup = true, AddressId = null }, takesTypedFee: false));
        Assert.True(OrderChangeRules.NeedsNewFee(new Order { Fulfillment = OrderFulfillment.Pickup }, Same(), takesTypedFee: false));
        Assert.False(OrderChangeRules.NeedsNewFee(
            new Order { Fulfillment = OrderFulfillment.Pickup }, Same() with { Pickup = true, AddressId = null }, takesTypedFee: false));
    }

    [Theory]
    [InlineData(15_000L, true, true)] // the cook corrected the fee
    [InlineData(1_500L, true, false)] // the form sends the order's own fee back
    [InlineData(null, true, false)]
    [InlineData(15_000L, false, false)] // the fee comes from the terms here, not from the keyboard
    public void NeedsNewFee_ForATypedFee_OnlyWhereItCounts(long? typed, bool takesTypedFee, bool expected) =>
        Assert.Equal(expected, OrderChangeRules.NeedsNewFee(Delivery(), Same(typed), takesTypedFee));

    [Fact]
    public void LockedAfterClose_TheWayItIsHandedOverAndTheAddress()
    {
        Assert.Null(OrderChangeRules.LockedAfterClose(Delivery(), Same(typedFee: 9_000, linesChanged: true)));
        Assert.Equal(OrderChangeLock.Address, OrderChangeRules.LockedAfterClose(Delivery(), Same() with { AddressId = 8 }));
        Assert.Equal(OrderChangeLock.Fulfillment, OrderChangeRules.LockedAfterClose(Delivery(), Same() with { Pickup = true, AddressId = null }));

        // A taxi order is a delivery here: the terms chose the taxi, not the cook's form.
        Assert.Null(OrderChangeRules.LockedAfterClose(new Order { Fulfillment = OrderFulfillment.Taxi, AddressId = 7 }, Same()));
    }

    private static readonly DateOnly MenuDay = new(2026, 12, 3);

    private static DateTimeOffset Tashkent(int day, int hour, int minute) => TashkentTime.At(new DateOnly(2026, 12, day), new TimeOnly(hour, minute));

    private static DailyMenu Menu(MenuStatus status) => new() { Date = MenuDay, DeadlineAt = Tashkent(3, 11, 0), Status = status };

    [Fact]
    public void AfterTheClose_TheCookAdds_UntilTheEndOfTheNextTashkentDay()
    {
        Assert.True(OrderChangeRules.MayStillAdd(MenuDay, Tashkent(3, 11, 1)));
        Assert.True(OrderChangeRules.MayStillAdd(MenuDay, Tashkent(4, 23, 59)));
        Assert.False(OrderChangeRules.MayStillAdd(MenuDay, Tashkent(5, 0, 0)));
    }

    [Fact]
    public void AfterTheClose_TheCookChangesAndCancels_ForSevenDays()
    {
        Assert.True(OrderChangeRules.MayStillChange(MenuDay, Tashkent(5, 0, 0)));
        Assert.True(OrderChangeRules.MayStillChange(MenuDay, Tashkent(10, 23, 59)));
        Assert.False(OrderChangeRules.MayStillChange(MenuDay, Tashkent(11, 0, 0)));
    }

    [Theory]
    [InlineData(MenuStatus.Draft, false, false)]
    [InlineData(MenuStatus.Scheduled, false, false)]
    [InlineData(MenuStatus.Open, true, true)] // past its deadline: the cook's action closes it first
    [InlineData(MenuStatus.Closed, true, true)]
    [InlineData(MenuStatus.Delivered, false, false)]
    [InlineData(MenuStatus.Cancelled, false, false)]
    public void WhatTheCookMayDo_ByTheMenusStatus(MenuStatus status, bool add, bool change) => Assert.Equal(
        (add, change),
        (OrderChangeRules.CookCanAdd(Menu(status), Tashkent(3, 12, 0)),
            OrderChangeRules.CookCanChange(OrderStatus.Accepted, Menu(status), Tashkent(3, 12, 0))));

    [Fact]
    public void WhatTheCookMayDo_EndsWithTheMenusDays()
    {
        var menu = Menu(MenuStatus.Closed);

        Assert.Equal((false, true), May(menu, Tashkent(5, 0, 0)));
        Assert.Equal((false, false), May(menu, Tashkent(11, 0, 0)));

        // Still open: its deadline decides, even one moved past those days.
        var open = Menu(MenuStatus.Open);
        open.DeadlineAt = Tashkent(12, 11, 0);
        Assert.Equal((true, true), May(open, Tashkent(11, 0, 0)));

        static (bool Add, bool Change) May(DailyMenu menu, DateTimeOffset now) =>
            (OrderChangeRules.CookCanAdd(menu, now), OrderChangeRules.CookCanChange(OrderStatus.Accepted, menu, now));
    }

    [Theory]
    [InlineData(OrderStatus.Preparing, true)]
    [InlineData(OrderStatus.OnTheWay, true)]
    [InlineData(OrderStatus.Delivered, false)]
    [InlineData(OrderStatus.Cancelled, false)]
    public void CookCanChange_ByTheOrdersOwnState(OrderStatus status, bool expected) =>
        Assert.Equal(expected, OrderChangeRules.CookCanChange(status, Menu(MenuStatus.Closed), Tashkent(3, 12, 0)));
}
