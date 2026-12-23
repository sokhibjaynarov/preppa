using Microsoft.EntityFrameworkCore;
using Preppa.Domain.Cooks;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Infrastructure.Users;

/// <summary>
/// For everyone else who reads or writes a customer: who was erased (<see cref="CustomerEraser"/>), and how to keep somebody
/// from being erased until a transaction ends. A profile whose user has <c>deleted_at</c> is an erased one: a merge sets it
/// only on a phone customer whose last profile has moved.
/// </summary>
public static class ForgottenCustomers
{
    /// <summary>The customers the cook still has; an erased one is only a name on old orders.</summary>
    public static IQueryable<CookCustomer> Kept(this IQueryable<CookCustomer> customers) =>
        customers.Where(customer => customer.User.DeletedAt == null);

    /// <summary>In a transaction that holds the customer's <see cref="Orders.CustomerLock"/>, the answer stays true until its end.</summary>
    public static Task<bool> IsForgottenAsync(PreppaDbContext db, long cookCustomerId, CancellationToken cancellationToken) =>
        db.CookCustomers.AnyAsync(customer => customer.Id == cookCustomerId && customer.User.DeletedAt != null, cancellationToken);

    /// <summary>
    /// For what a person writes about themselves without <see cref="Orders.CustomerLock"/>: an erasure waits for the caller's
    /// transaction. False: it came first, and nothing may be written for them. True after an erasure too for somebody whose
    /// own row stays (a cook's owner, an admin): their profile is read, or held, after this and not before.
    /// </summary>
    public static async Task<bool> HoldPersonAsync(PreppaDbContext db, long userId, CancellationToken cancellationToken) =>
        (await db.Database.SqlQuery<long>(
            $"""SELECT id AS "Value" FROM users WHERE id = {userId} AND deleted_at IS NULL FOR KEY SHARE""")
            .ToListAsync(cancellationToken)).Count > 0;

    /// <summary>
    /// The same for what is written to one profile, by the cook or by the customer: false for every erased one, whoever it
    /// was.
    /// </summary>
    public static async Task<bool> HoldProfileAsync(
        PreppaDbContext db, long cookId, long cookCustomerId, CancellationToken cancellationToken) =>
        (await db.Database.SqlQuery<long>(
            $"""
            SELECT customer.id AS "Value" FROM cook_customers customer JOIN users person ON person.id = customer.user_id
            WHERE customer.id = {cookCustomerId} AND customer.cook_id = {cookId} AND person.deleted_at IS NULL
            FOR KEY SHARE OF customer
            """)
            .ToListAsync(cancellationToken)).Count > 0;

    /// <summary>
    /// The customers the reminder job is about to read and write to: an erasure waits until the messages are queued, and
    /// then deletes them.
    /// </summary>
    public static Task HoldRemindedAsync(PreppaDbContext db, long cookId, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM cook_customers WHERE cook_id = {cookId} AND reminders_enabled AND can_message FOR KEY SHARE", cancellationToken);
}
