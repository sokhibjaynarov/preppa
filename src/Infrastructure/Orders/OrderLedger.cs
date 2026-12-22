using Microsoft.EntityFrameworkCore;
using Preppa.Domain.Finance;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Infrastructure.Orders;

/// <summary>
/// What the ledger says about one order (step 10). Charged: <c>order_charge</c> + <c>adjustment</c> (negative = owed).
/// Paid: <c>payment</c> + <c>refund</c> (a refund gives back what was paid over the total), never above the order total.
/// </summary>
public static class OrderLedger
{
    /// <summary>Paid on the order: its payment entries less its refunds.</summary>
    public static Task<long> PaidAsync(PreppaDbContext db, long orderId, CancellationToken cancellationToken) =>
        db.LedgerEntries
            .Where(entry => entry.OrderId == orderId && (entry.Type == LedgerEntryType.Payment || entry.Type == LedgerEntryType.Refund))
            .SumAsync(entry => entry.Amount, cancellationToken);

    /// <summary><see cref="PaidAsync"/> for many orders at once: by order id, without the orders nothing was paid on.</summary>
    /// <param name="entries">The ledger the caller may read: the tenant's, or a platform query with its cook id.</param>
    public static Task<Dictionary<long, long>> PaidByOrderAsync(
        IQueryable<LedgerEntry> entries, IReadOnlyCollection<long> orderIds, CancellationToken cancellationToken) =>
        entries.AsNoTracking()
            .Where(entry => entry.OrderId != null && orderIds.Contains(entry.OrderId.Value)
                && (entry.Type == LedgerEntryType.Payment || entry.Type == LedgerEntryType.Refund))
            .GroupBy(entry => entry.OrderId!.Value)
            .Select(group => new { OrderId = group.Key, Paid = group.Sum(entry => entry.Amount) })
            .ToDictionaryAsync(row => row.OrderId, row => row.Paid, cancellationToken);

    /// <summary>Charged for the order: its charge and post-close adjustments (negative: owed).</summary>
    public static Task<long> ChargedAsync(PreppaDbContext db, long orderId, CancellationToken cancellationToken) =>
        db.LedgerEntries
            .Where(entry => entry.OrderId == orderId && (entry.Type == LedgerEntryType.OrderCharge || entry.Type == LedgerEntryType.Adjustment))
            .SumAsync(entry => entry.Amount, cancellationToken);
}
