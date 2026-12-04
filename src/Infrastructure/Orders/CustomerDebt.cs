using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Orders;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Infrastructure.Orders;

/// <summary>
/// A customer's debt at one cook (SPEC "Qarz (balans)"): the debt in the ledger plus the open credit ("nasiya")
/// orders not in the ledger yet (not cancelled, not delivered, no ledger entry). The credit limit check and the
/// customer's "Qarzim" screen both use this one formula, so the screen never shows less than the limit counts.
/// </summary>
/// <param name="LedgerBalance">Sum of the ledger: negative is debt, positive is money paid ahead.</param>
/// <param name="OpenCreditOrders">Total of the open credit orders that have no ledger entry yet.</param>
public sealed record CustomerDebt(long LedgerBalance, long OpenCreditOrders)
{
    /// <summary>Whole so'm the customer owes: ledger debt (never below zero) plus the open credit orders.</summary>
    public long Total => Math.Max(0, -LedgerBalance) + OpenCreditOrders;

    /// <param name="exceptOrderId">An order whose new total the caller adds itself (an order being changed).</param>
    public static async Task<CustomerDebt> ComputeAsync(
        OshpazimDbContext db, long cookCustomerId, long? exceptOrderId, CancellationToken cancellationToken)
    {
        var ledger = await db.LedgerEntries
            .Where(entry => entry.CookCustomerId == cookCustomerId)
            .SumAsync(entry => entry.Amount, cancellationToken);

        var open = await db.Orders
            .Where(order => order.CookCustomerId == cookCustomerId
                && order.PaymentMethod == OrderPaymentMethod.Credit
                && order.Status != OrderStatus.Cancelled
                && order.Status != OrderStatus.Delivered
                && order.Id != exceptOrderId
                && !db.LedgerEntries.Any(entry => entry.OrderId == order.Id))
            .SumAsync(order => order.Total, cancellationToken);

        return new CustomerDebt(ledger, open);
    }
}
