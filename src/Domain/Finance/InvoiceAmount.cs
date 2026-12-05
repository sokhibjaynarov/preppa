namespace Oshpazim.Domain.Finance;

/// <summary>The one invoice formula (plan decision 3): monthly price + per-order price × billed orders, whole so'm.</summary>
public static class InvoiceAmount
{
    /// <exception cref="ArgumentOutOfRangeException">A negative input.</exception>
    /// <exception cref="OverflowException">The amount does not fit a <see cref="long"/> (never a silently wrong sum).</exception>
    public static long Of(long monthlyPrice, long perOrderPrice, long orderCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(monthlyPrice);
        ArgumentOutOfRangeException.ThrowIfNegative(perOrderPrice);
        ArgumentOutOfRangeException.ThrowIfNegative(orderCount);
        return checked(monthlyPrice + (perOrderPrice * orderCount));
    }
}
