using Preppa.Domain.Orders;

namespace Preppa.Domain.Tests.Orders;

public sealed class OrderVersionTests
{
    private static Order Order() => new()
    {
        Status = OrderStatus.Accepted, Fulfillment = OrderFulfillment.Delivery, AddressId = 7, DeliveryFee = 5_000,
        PaymentMethod = OrderPaymentMethod.Cash, Comment = "piyozsiz",
    };

    private static string Of(Order order) => OrderVersion.Of(order, [(5, 2), (9, 1)]);

    [Fact]
    public void TheSameOrder_HasTheSameVersion_InWhateverOrderItsLinesAreRead()
    {
        var version = Of(Order());

        Assert.Equal(version, OrderVersion.Of(Order(), [(9, 1), (5, 2)]));
        Assert.Matches("^[0-9a-f]{16}$", version);
    }

    [Theory]
    [InlineData("status")]
    [InlineData("fulfillment")]
    [InlineData("address")]
    [InlineData("no address")]
    [InlineData("fee")]
    [InlineData("payment method")]
    [InlineData("comment")]
    [InlineData("no comment")]
    public void AnythingAnEditCanChange_ChangesTheVersion(string changed)
    {
        var order = Order();
        switch (changed)
        {
            case "status": order.Status = OrderStatus.Preparing; break;
            case "fulfillment": order.Fulfillment = OrderFulfillment.Taxi; break;
            case "address": order.AddressId = 8; break;
            case "no address": order.AddressId = null; break;
            case "fee": order.DeliveryFee = 6_000; break;
            case "payment method": order.PaymentMethod = OrderPaymentMethod.Card; break;
            case "comment": order.Comment = "achchiqsiz"; break;
            case "no comment": order.Comment = null; break;
            default: throw new ArgumentOutOfRangeException(nameof(changed), changed, null);
        }

        Assert.NotEqual(Of(Order()), Of(order));
    }

    [Fact]
    public void ItsLines_ChangeTheVersion()
    {
        var version = Of(Order());

        Assert.NotEqual(version, OrderVersion.Of(Order(), [(5, 3), (9, 1)]));
        Assert.NotEqual(version, OrderVersion.Of(Order(), [(5, 2)]));
        Assert.NotEqual(version, OrderVersion.Of(Order(), [(5, 2), (9, 1), (10, 1)]));
        Assert.NotEqual(OrderVersion.Of(Order(), [(1, 12)]), OrderVersion.Of(Order(), [(11, 2)]));
    }

    /// <summary>A form is not refused because the cook took the money or said "Tayyor" while it was open.</summary>
    [Fact]
    public void WhatNoEditTouches_LeavesTheVersion()
    {
        var order = Order();
        order.PaidStatus = PaidStatus.Paid;
        order.ReadyAt = DateTimeOffset.UnixEpoch;

        Assert.Equal(Of(Order()), Of(order));
    }
}
