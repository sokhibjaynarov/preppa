using Microsoft.EntityFrameworkCore;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Infrastructure.Orders;

/// <summary>
/// One customer's money, one writer at a time (step 10, decision 12): a transaction-scoped advisory lock on the
/// customer, taken first by a payment, a post-close edit and a cancel. Lock order: customer, then menu (FOR SHARE),
/// then orders (FOR UPDATE, id order). Several customers: in id order. The menu close does not take it (it only adds
/// charges to orders nobody else may touch until it commits). Needs an open transaction.
/// </summary>
public static class CustomerLock
{
    public static async Task TakeAsync(OshpazimDbContext db, long cookCustomerId, CancellationToken cancellationToken) =>
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended('customer_debt:' || {cookCustomerId}::text, 0))", cancellationToken);

    public static async Task TakeAsync(OshpazimDbContext db, IEnumerable<long> cookCustomerIds, CancellationToken cancellationToken)
    {
        foreach (var id in cookCustomerIds.Distinct().Order())
        {
            await TakeAsync(db, id, cancellationToken);
        }
    }
}
