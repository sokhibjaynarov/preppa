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
}
