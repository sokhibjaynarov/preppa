using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Finance;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Infrastructure.Orders;

/// <summary>
/// What the ledger says about one order (step 10). Charged: <c>order_charge</c> + <c>adjustment</c> (negative = owed).
/// Paid: <c>payment</c> + <c>refund</c> (a refund gives back what was paid over the total), never above the order total.
/// </summary>
public static class OrderLedger
{
    /// <summary>Paid on the order: its payment entries less its refunds.</summary>
    public static Task<long> PaidAsync(OshpazimDbContext db, long orderId, CancellationToken cancellationToken) =>
        db.LedgerEntries
            .Where(entry => entry.OrderId == orderId && (entry.Type == LedgerEntryType.Payment || entry.Type == LedgerEntryType.Refund))
            .SumAsync(entry => entry.Amount, cancellationToken);

    /// <summary>Charged for the order: its charge and post-close adjustments (negative: owed).</summary>
    public static Task<long> ChargedAsync(OshpazimDbContext db, long orderId, CancellationToken cancellationToken) =>
        db.LedgerEntries
            .Where(entry => entry.OrderId == orderId && (entry.Type == LedgerEntryType.OrderCharge || entry.Type == LedgerEntryType.Adjustment))
            .SumAsync(entry => entry.Amount, cancellationToken);
}
