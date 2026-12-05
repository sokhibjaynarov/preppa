namespace Oshpazim.Domain.Finance;

/// <summary>An order that may take part of a payment: what is still owed on it (whole so'm) and its menu's date.</summary>
public sealed record AllocationOrder(long OrderId, DateOnly MenuDate, long Remaining);

/// <summary>Part of a payment put on one order; <see cref="Settles"/> when it pays the order off.</summary>
public sealed record Allocation(long OrderId, long Amount, bool Settles);

/// <summary>
/// A payment by total amount (SPEC "Qarz (balans)", step 10): orders are settled oldest first — the menu's date,
/// then the order id — and the last one may be paid only in part (it stays unpaid with the rest still owed).
/// Orders with nothing left are skipped. The amounts always add up to the payment.
/// </summary>
public static class PaymentAllocation
{
    public static IReadOnlyList<Allocation> Allocate(IEnumerable<AllocationOrder> orders, long amount)
    {
        var owed = orders.Where(order => order.Remaining > 0).OrderBy(order => order.MenuDate).ThenBy(order => order.OrderId).ToList();
        if (amount <= 0 || amount > owed.Sum(order => order.Remaining))
        {
            throw new ArgumentOutOfRangeException(nameof(amount), amount, "A payment is above zero and at most what is owed.");
        }

        var result = new List<Allocation>();
        var left = amount;
        foreach (var order in owed)
        {
            if (left == 0)
            {
                break;
            }

            var part = Math.Min(left, order.Remaining);
            result.Add(new Allocation(order.OrderId, part, part == order.Remaining));
            left -= part;
        }

        return result;
    }
}
