namespace Preppa.Domain.Orders;

/// <summary>
/// What is still to be collected on an order: one rule for the deadline summary, the cook's courier screen, the courier's
/// page and cash, and the reconciliation. <c>paid</c> is what was paid on the order: its payments less its refunds.
/// </summary>
public static class OrderDue
{
    /// <summary>The total less what was paid, never below 0; nothing is owed on a cancelled order.</summary>
    public static long Remaining(Order order, long paid)
    {
        ArgumentNullException.ThrowIfNull(order);
        return order.Status == OrderStatus.Cancelled ? 0 : Math.Max(0, order.Total - paid);
    }

    /// <summary>What of it is collected in cash: a card order is paid by transfer, nobody takes cash for it.</summary>
    public static long CashToCollect(Order order, long paid)
    {
        ArgumentNullException.ThrowIfNull(order);
        return order.PaymentMethod == OrderPaymentMethod.Cash ? Remaining(order, paid) : 0;
    }
}
