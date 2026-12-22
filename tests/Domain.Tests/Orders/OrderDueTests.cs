using Preppa.Domain.Orders;

namespace Preppa.Domain.Tests.Orders;

public sealed class OrderDueTests
{
    [Theory]
    [InlineData(0, 35_000)] // nothing paid yet
    [InlineData(20_000, 15_000)] // paid in part: only the rest
    [InlineData(35_000, 0)]
    [InlineData(40_000, 0)] // never below zero: there is no customer credit
    public void Remaining_IsTheTotalLessWhatWasPaid(long paid, long expected)
    {
        var order = new Order { Total = 35_000, PaymentMethod = OrderPaymentMethod.Cash, Status = OrderStatus.Preparing };

        Assert.Equal(expected, OrderDue.Remaining(order, paid));
        Assert.Equal(expected, OrderDue.CashToCollect(order, paid));
    }

    [Fact]
    public void CancelledOrder_OwesNothing()
    {
        var order = new Order { Total = 35_000, PaymentMethod = OrderPaymentMethod.Cash, Status = OrderStatus.Cancelled };

        Assert.Equal((0L, 0L), (OrderDue.Remaining(order, 0), OrderDue.CashToCollect(order, 0)));
    }

    [Fact]
    public void CardOrder_IsOwed_ButNobodyCollectsCashForIt()
    {
        var order = new Order { Total = 35_000, PaymentMethod = OrderPaymentMethod.Card, Status = OrderStatus.Delivered };

        Assert.Equal((35_000L, 0L), (OrderDue.Remaining(order, 0), OrderDue.CashToCollect(order, 0)));
    }
}
