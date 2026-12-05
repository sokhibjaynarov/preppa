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

    /// <summary>A customer with no ledger entries and no open credit orders.</summary>
    public static readonly CustomerDebt None = new(0, 0);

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

    /// <summary>
    /// Every customer of the context's cook at once (the customer list, DebtReminders): the same formula as
    /// <see cref="ComputeAsync"/>, grouped in two queries. Customers with neither part are left out: use
    /// <c>GetValueOrDefault(id, None)</c>.
    /// </summary>
    public static async Task<IReadOnlyDictionary<long, CustomerDebt>> ComputeManyAsync(
        OshpazimDbContext db, CancellationToken cancellationToken)
    {
        var ledger = await db.LedgerEntries
            .GroupBy(entry => entry.CookCustomerId)
            .Select(group => new { CookCustomerId = group.Key, Sum = group.Sum(entry => entry.Amount) })
            .ToDictionaryAsync(row => row.CookCustomerId, row => row.Sum, cancellationToken);

        var open = await db.Orders
            .Where(order => order.PaymentMethod == OrderPaymentMethod.Credit
                && order.Status != OrderStatus.Cancelled
                && order.Status != OrderStatus.Delivered
                && !db.LedgerEntries.Any(entry => entry.OrderId == order.Id))
            .GroupBy(order => order.CookCustomerId)
            .Select(group => new { CookCustomerId = group.Key, Sum = group.Sum(order => order.Total) })
            .ToDictionaryAsync(row => row.CookCustomerId, row => row.Sum, cancellationToken);

        return ledger.Keys.Union(open.Keys).ToDictionary(
            id => id,
            id => new CustomerDebt(ledger.GetValueOrDefault(id), open.GetValueOrDefault(id)));
    }
}
