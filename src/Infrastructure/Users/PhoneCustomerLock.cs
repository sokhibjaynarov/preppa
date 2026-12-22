using Microsoft.EntityFrameworkCore;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Infrastructure.Users;

/// <summary>
/// One phone is one profile at a cook. The phone is on the user and the profile is the cook's, so no unique index can keep
/// them to one: whoever looks for a profile with a phone and then creates or moves one takes this transaction-scoped
/// advisory lock first (before any row lock). That is the cook adding a phone customer, and
/// <see cref="CustomerProfileMerger"/> for a verified contact and for the customer's own first entry. Needs an open
/// transaction.
/// </summary>
public static class PhoneCustomerLock
{
    /// <param name="phoneE164">Normalized, as <c>users.phone</c> stores it: another spelling would be another lock.</param>
    public static async Task TakeAsync(PreppaDbContext db, long cookId, string phoneE164, CancellationToken cancellationToken) =>
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended('phone_customer:' || {cookId}::text || ':' || {phoneE164}, 0))", cancellationToken);
}
