using Microsoft.EntityFrameworkCore;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Infrastructure.Orders;

/// <summary>
/// One customer's orders and money, one writer at a time (step 10, decision 12): a transaction-scoped advisory lock on the
/// customer, taken first by an order, its edit and its cancel, a payment, a receipt and by erasing the customer's data
/// (<see cref="Users.CustomerEraser"/>). Lock order: customer, then menu (FOR SHARE), then orders (FOR UPDATE, id order). Several customers: in id order. The menu close does not take it (it only adds
/// charges to orders nobody else may touch until it commits). Needs an open transaction.
/// </summary>
public static class CustomerLock
{
    public static async Task TakeAsync(PreppaDbContext db, long cookCustomerId, CancellationToken cancellationToken) =>
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended('customer_debt:' || {cookCustomerId}::text, 0))", cancellationToken);

    public static async Task TakeAsync(PreppaDbContext db, IEnumerable<long> cookCustomerIds, CancellationToken cancellationToken)
    {
        foreach (var id in cookCustomerIds.Distinct().Order())
        {
            await TakeAsync(db, id, cancellationToken);
        }
    }
}
