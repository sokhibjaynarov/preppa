using Microsoft.EntityFrameworkCore;
using Preppa.Domain.Finance;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Infrastructure.Orders;

/// <summary>
/// What a customer has not paid yet at one cook ("to'lanmagan", SPEC "To'lanmagan summa"): the ledger's debt, never below
/// zero. There is no credit ("nasiya") since 2026-12-07: an order reaches the ledger when its menu closes, and stays
/// unpaid only until the cash or card payment is recorded. The cook's list, the customer card and the report use this
/// one formula; the customer's own screen also counts the cash a courier took and the cook has not confirmed yet
/// (<see cref="ForCustomerAsync"/>).
/// </summary>
/// <param name="LedgerBalance">Sum of the ledger: negative is unpaid, never above zero (no customer credit).</param>
public sealed record CustomerDebt(long LedgerBalance)
{
    /// <summary>Whole so'm the customer has not paid yet.</summary>
    public long Total => Math.Max(0, -LedgerBalance);

    /// <summary>A customer with no ledger entries.</summary>
    public static readonly CustomerDebt None = new(0);

    public static async Task<CustomerDebt> ComputeAsync(PreppaDbContext db, long cookCustomerId, CancellationToken cancellationToken) =>
        new(await db.LedgerEntries
            .Where(entry => entry.CookCustomerId == cookCustomerId)
            .SumAsync(entry => entry.Amount, cancellationToken));

    /// <summary>
    /// The customer's own "To'lanmagan" (2026-12-08): <see cref="Total"/> less the cash a courier took and the cook has
    /// not confirmed yet (<c>payments</c> pending; each at most its order's remaining amount, so never below zero).
    /// </summary>
    public static async Task<long> ForCustomerAsync(PreppaDbContext db, long cookCustomerId, CancellationToken cancellationToken)
    {
        var debt = await ComputeAsync(db, cookCustomerId, cancellationToken);
        var pending = await PendingCourierCash(db, cookCustomerId).SumAsync(payment => payment.Amount, cancellationToken);
        return Math.Max(0, debt.Total - pending);
    }

    /// <summary>
    /// Cash couriers took from the customer and the cook has not confirmed yet (step 13; only a courier's payment is ever
    /// pending). It is in no ledger entry: the customer's own sum counts it as paid, the cook's does not, and the
    /// customer card tells the cook about it.
    /// </summary>
    public static IQueryable<Payment> PendingCourierCash(PreppaDbContext db, long cookCustomerId) =>
        db.Payments.Where(payment => payment.CookCustomerId == cookCustomerId && payment.Status == PaymentStatus.Pending);

    /// <summary>
    /// Every customer of the context's cook at once (the customer list, the report): the same formula as
    /// <see cref="ComputeAsync"/>, in one query. Customers with no ledger entry are left out: use
    /// <c>GetValueOrDefault(id, None)</c>.
    /// </summary>
    public static async Task<IReadOnlyDictionary<long, CustomerDebt>> ComputeManyAsync(
        PreppaDbContext db, CancellationToken cancellationToken) =>
        await db.LedgerEntries
            .GroupBy(entry => entry.CookCustomerId)
            .Select(group => new { CookCustomerId = group.Key, Sum = group.Sum(entry => entry.Amount) })
            .ToDictionaryAsync(row => row.CookCustomerId, row => new CustomerDebt(row.Sum), cancellationToken);
}
