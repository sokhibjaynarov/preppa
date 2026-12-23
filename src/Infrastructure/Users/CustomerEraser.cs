using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Preppa.Domain.Cooks;
using Preppa.Domain.Platform;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Audit;
using Preppa.Infrastructure.Orders;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Receipts;

namespace Preppa.Infrastructure.Users;

/// <param name="Cooks">The cooks who hold something about the person, by name.</param>
/// <param name="Blockers">What has to be settled first; empty: nothing.</param>
public sealed record ForgetState(IReadOnlyList<string> Cooks, IReadOnlyList<ForgetBlocker> Blockers);

public enum ForgetOutcome
{
    /// <summary>Erased, now or by an earlier request.</summary>
    Forgotten,

    /// <summary>Nothing changed: see <see cref="ForgetResult.State"/>.</summary>
    Blocked,

    /// <summary>The cook asked, but the customer uses Telegram: they erase their data themselves, at every cook.</summary>
    HasTelegram,

    /// <summary>The cook has no such customer.</summary>
    NotFound,
}

/// <param name="State">Only with <see cref="ForgetOutcome.Blocked"/>.</param>
public sealed record ForgetResult(ForgetOutcome Outcome, ForgetState? State = null);

/// <summary>
/// Erases a customer's personal data (SPEC "Boshqa qoidalar"). Every profile stays with its orders, payments and ledger,
/// and so does every sum, but it belongs to a nameless user from then on (<see cref="ForgottenCustomer"/>). The person's own
/// row is blanked, so nobody here knows them any more and their next visit makes a new one; a cook's owner, an admin and
/// somebody who is just taking a cook over keep theirs. Platform code like <see cref="CustomerProfileMerger"/>: its own
/// scope, no tenant.
/// The locks are the other writers', in their order: the phone at each cook (<see cref="PhoneCustomerLock"/>), each
/// profile's money (<see cref="CustomerLock"/>), the person's row. What stands in the way is read under them, so an order, a
/// payment, a receipt or a merge of the same moment is either seen here or finds nobody afterwards
/// (<see cref="ForgottenCustomers"/>).
/// </summary>
public sealed class CustomerEraser(IServiceScopeFactory scopeFactory, TimeProvider time, ILogger<CustomerEraser> logger)
{
    public const string AuditAction = "customer.forgotten";

    private const string AuditEntity = "cook_customer";

    private const int MaxAttempts = 5;

    private const string OfPersonalKind = """{"kind": "personal"}""";

    private static readonly string NoAddress = new AddressSnapshot(
        AddressKind.Personal, ForgottenCustomer.Blank, null, null, null, null, null, null, null, null, null, null).ToJson();

    private sealed record Profile(long Id, long CookId);

    private sealed record Person(long UserId, long? TelegramUserId, string? Phone, IReadOnlyList<Profile> Profiles)
    {
        public List<long> ProfileIds => [.. Profiles.Select(profile => profile.Id)];

        /// <summary>Whether the locks taken for <paramref name="other"/> are this person's too.</summary>
        public bool HasLocksOf(Person other) =>
            UserId == other.UserId && Phone == other.Phone && Profiles.SequenceEqual(other.Profiles);
    }

    /// <summary>Whom to erase, or why there is nobody to.</summary>
    private sealed record Found(Person? Person, ForgetOutcome Otherwise = default);

    /// <summary>What the person is told before they decide.</summary>
    public async Task<ForgetState> StateAsync(long userId, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        return (await FindPersonAsync(db, userId, cancellationToken)).Person is { } person
            ? await StateAsync(db, person, cancellationToken)
            : new ForgetState([], []);
    }

    /// <summary>The person asked themselves: at every cook.</summary>
    public Task<ForgetResult> ForgetAsync(long userId, CancellationToken cancellationToken) =>
        RunAsync(db => FindPersonAsync(db, userId, cancellationToken), cook: null, cancellationToken);

    /// <summary>The cook asked for a phone customer of theirs, who has no Mini App to do it in.</summary>
    public Task<ForgetResult> ForgetPhoneCustomerAsync(
        long cookId, long cookCustomerId, AuditActor cook, CancellationToken cancellationToken) =>
        RunAsync(db => FindPhoneCustomerAsync(db, cookId, cookCustomerId, cancellationToken), cook, cancellationToken);

    private async Task<ForgetResult> RunAsync(
        Func<PreppaDbContext, Task<Found>> find, AuditActor? cook, CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            try
            {
                if (await TryAsync(db, find, cook, cancellationToken) is { } result)
                {
                    await transaction.CommitAsync(cancellationToken);
                    return result;
                }
            }
            catch (PostgresException error) when (error.SqlState == PostgresErrorCodes.DeadlockDetected && attempt < MaxAttempts)
            {
                // The outbox sender holds a message when it turns can_message off (403); here the messages come last.
                logger.LogInformation("Erasing a customer's data met another writer (attempt {Attempt}): again.", attempt);
            }
        }

        throw new InvalidOperationException($"A customer's profiles changed during each of {MaxAttempts} attempts to erase their data.");
    }

    /// <returns>Null: the phone or a profile changed before the locks were taken, so they are the wrong ones.</returns>
    private async Task<ForgetResult?> TryAsync(
        PreppaDbContext db, Func<PreppaDbContext, Task<Found>> find, AuditActor? cook, CancellationToken cancellationToken)
    {
        var before = await find(db);
        if (before.Person is not { } seen)
        {
            return new ForgetResult(before.Otherwise);
        }

        await LockAsync(db, seen, cancellationToken);
        var found = await find(db);
        if (found.Person is not { } person)
        {
            return new ForgetResult(found.Otherwise);
        }

        if (!person.HasLocksOf(seen))
        {
            return null;
        }

        var state = await StateAsync(db, person, cancellationToken);
        if (state.Blockers.Count > 0)
        {
            return new ForgetResult(ForgetOutcome.Blocked, state);
        }

        await EraseAsync(db, person, cook, cancellationToken);
        logger.LogInformation(
            "Erasing the customer data of user {UserId}: profiles {ProfileIds}.", person.UserId, string.Join(", ", person.ProfileIds));
        return new ForgetResult(ForgetOutcome.Forgotten);
    }

    private static async Task<Found> FindPersonAsync(PreppaDbContext db, long userId, CancellationToken cancellationToken)
    {
        var user = await Users(db).AsNoTracking()
            .Where(row => row.Id == userId && row.DeletedAt == null)
            .Select(row => new { row.TelegramUserId, row.Phone })
            .SingleOrDefaultAsync(cancellationToken);
        if (user is null)
        {
            return new Found(null, ForgetOutcome.Forgotten);
        }

        var profiles = await Profiles(db)
            .Where(profile => profile.UserId == userId)
            .OrderBy(profile => profile.Id)
            .Select(profile => new Profile(profile.Id, profile.CookId))
            .ToListAsync(cancellationToken);
        return new Found(new Person(userId, user.TelegramUserId, user.Phone, profiles));
    }

    private static async Task<Found> FindPhoneCustomerAsync(
        PreppaDbContext db, long cookId, long cookCustomerId, CancellationToken cancellationToken)
    {
        var customer = await Profiles(db)
            .Where(profile => profile.Id == cookCustomerId && profile.CookId == cookId)
            .Select(profile => new { profile.UserId, profile.User.TelegramUserId, profile.User.Phone, IsErased = profile.User.DeletedAt != null })
            .SingleOrDefaultAsync(cancellationToken);
        return customer switch
        {
            null => new Found(null, ForgetOutcome.NotFound),
            { IsErased: true } => new Found(null, ForgetOutcome.Forgotten),
            { TelegramUserId: not null } => new Found(null, ForgetOutcome.HasTelegram),
            _ => new Found(new Person(customer.UserId, null, customer.Phone, [new Profile(cookCustomerId, cookId)])),
        };
    }

    private static async Task LockAsync(PreppaDbContext db, Person person, CancellationToken cancellationToken)
    {
        if (person.Phone is { } phone)
        {
            foreach (var cookId in person.Profiles.Select(profile => profile.CookId).Order())
            {
                await PhoneCustomerLock.TakeAsync(db, cookId, phone, cancellationToken);
            }
        }

        await CustomerLock.TakeAsync(db, person.ProfileIds, cancellationToken);
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM users WHERE id = {person.UserId} FOR UPDATE", cancellationToken);
    }

    private async Task<ForgetState> StateAsync(PreppaDbContext db, Person person, CancellationToken cancellationToken)
    {
        var cookIds = person.Profiles.Select(profile => profile.CookId).ToList();
        var cooks = await db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
            .Where(cook => cookIds.Contains(cook.Id))
            .OrderBy(cook => cook.DisplayName)
            .Select(cook => cook.DisplayName)
            .ToListAsync(cancellationToken);
        return new ForgetState(cooks, await ForgetBlockers.FindAsync(db, person.ProfileIds, time.GetUtcNow(), cancellationToken));
    }

    private async Task EraseAsync(PreppaDbContext db, Person person, AuditActor? cook, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var ownCooks = await db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
            .Where(row => row.OwnerUserId == person.UserId)
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);
        foreach (var profile in person.Profiles)
        {
            // What somebody did at the cook they own, they did as the cook.
            long? author = ownCooks.Contains(profile.CookId) ? null : person.UserId;
            await EraseProfileAsync(db, profile, author, cook, now, cancellationToken);
        }

        await ReceiptRetention.ForgetAsync(db, person.ProfileIds, cancellationToken);
        await db.PhoneVerificationRequests.Where(request => request.UserId == person.UserId).ExecuteDeleteAsync(cancellationToken);
        await db.LocationRequests.Where(request => request.UserId == person.UserId).ExecuteDeleteAsync(cancellationToken);

        var stays = ownCooks.Count > 0 || await HasAnotherRoleAsync(db, person.UserId, now, cancellationToken);
        if (!stays)
        {
            await db.RegistrationDrafts.Where(draft => draft.UserId == person.UserId).ExecuteDeleteAsync(cancellationToken);
            await BlankAsync(Users(db).Where(user => user.Id == person.UserId), now, cancellationToken);
        }

        // The phone customers they once were, at whichever cook: merged rows, kept with a name and a phone.
        var merged = await ForgetMergesAsync(db, person, cancellationToken);
        var phone = person.TelegramUserId is null ? null : person.Phone;
        await BlankAsync(
            Users(db).Where(user => user.TelegramUserId == null && user.DeletedAt != null && !user.CustomerProfiles.Any()
                && (merged.Contains(user.Id) || (phone != null && user.Phone == phone))),
            now, cancellationToken);

        // Last: a message somebody queued before one of the rows above was theirs to change is here by now.
        if (person.TelegramUserId is long chatId)
        {
            await ForgetChatAsync(db, chatId, stays ? ownCooks : null, cancellationToken);
        }
    }

    /// <summary>One cook's side: the profile and everything of the person that hangs on it.</summary>
    /// <param name="author">The person, where the rows name who made them; null: leave them.</param>
    private static async Task EraseProfileAsync(
        PreppaDbContext db, Profile profile, long? author, AuditActor? cook, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var language = await db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
            .Where(row => row.Id == profile.CookId)
            .Select(row => row.Owner == null ? Cook.LanguageWithoutOwner : row.Owner.Language)
            .SingleAsync(cancellationToken);
        var nameless = new User { FirstName = ForgottenCustomer.Name(language), Language = language, DeletedAt = now };
        db.Users.Add(nameless);
        db.AuditLog.Add(new AuditLogEntry
        {
            ActorType = cook?.Type ?? AuditActorType.System,
            ActorUserId = cook?.UserId,
            CookId = profile.CookId,
            Action = AuditAction,
            Entity = AuditEntity,
            EntityId = profile.Id.ToString(CultureInfo.InvariantCulture),

            // Never which user it was: that would lead from the nameless profile to a cook or an admin who stays.
            After = cook is null ? """{"by": "customer"}""" : null,
            CreatedAt = now,
        });
        await db.SaveChangesAsync(cancellationToken);

        await Profiles(db).Where(row => row.Id == profile.Id).ExecuteUpdateAsync(
            set => set.SetProperty(row => row.UserId, nameless.Id)
                .SetProperty(row => row.DefaultAddressId, (long?)null)
                .SetProperty(row => row.RemindersEnabled, false)
                .SetProperty(row => row.CanMessage, false),
            cancellationToken);
        await db.Addresses.IgnoreQueryFilters([TenantFilter.Name]).Where(address => address.CookCustomerId == profile.Id).ExecuteUpdateAsync(
            set => set.SetProperty(address => address.Active, false)
                .SetProperty(address => address.Name, ForgottenCustomer.Blank)
                .SetProperty(address => address.AddressText, ForgottenCustomer.Blank)
                .SetProperty(address => address.Lat, (double?)null)
                .SetProperty(address => address.Lng, (double?)null)
                .SetProperty(address => address.Entrance, (string?)null)
                .SetProperty(address => address.Floor, (string?)null)
                .SetProperty(address => address.Apartment, (string?)null)
                .SetProperty(address => address.Landmark, (string?)null)
                .SetProperty(address => address.Note, (string?)null)
                .SetProperty(address => address.ClientRequestId, (Guid?)null),
            cancellationToken);

        var orders = db.Orders.IgnoreQueryFilters([TenantFilter.Name]).Where(order => order.CookCustomerId == profile.Id);
        await orders.Where(order => order.Comment != null)
            .ExecuteUpdateAsync(set => set.SetProperty(order => order.Comment, (string?)null), cancellationToken);
        await orders.Where(order => EF.Functions.JsonContains(order.AddressSnapshot, OfPersonalKind))
            .ExecuteUpdateAsync(set => set.SetProperty(order => order.AddressSnapshot, NoAddress), cancellationToken);
        var payments = db.Payments.IgnoreQueryFilters([TenantFilter.Name]).Where(payment => payment.CookCustomerId == profile.Id);
        await payments.Where(payment => payment.Note != null)
            .ExecuteUpdateAsync(set => set.SetProperty(payment => payment.Note, (string?)null), cancellationToken);
        if (author is null)
        {
            return;
        }

        await orders.Where(order => order.CreatedBy == author)
            .ExecuteUpdateAsync(set => set.SetProperty(order => order.CreatedBy, nameless.Id), cancellationToken);
        await payments.Where(payment => payment.CreatedBy == author)
            .ExecuteUpdateAsync(set => set.SetProperty(payment => payment.CreatedBy, nameless.Id), cancellationToken);
        await db.LedgerEntries.IgnoreQueryFilters([TenantFilter.Name])
            .Where(entry => entry.CookCustomerId == profile.Id && entry.CreatedBy == author)
            .ExecuteUpdateAsync(set => set.SetProperty(entry => entry.CreatedBy, nameless.Id), cancellationToken);
        await db.Events.IgnoreQueryFilters([TenantFilter.Name])
            .Where(entry => entry.CookId == profile.CookId && entry.UserId == author)
            .ExecuteUpdateAsync(set => set.SetProperty(entry => entry.UserId, nameless.Id), cancellationToken);
    }

    /// <summary>
    /// The audit of a merge says which phone customer became which user: the rows stay, both ids go.
    /// </summary>
    /// <returns>Those phone customers.</returns>
    private static async Task<List<long>> ForgetMergesAsync(PreppaDbContext db, Person person, CancellationToken cancellationToken)
    {
        var profileIds = person.Profiles.Select(profile => profile.Id.ToString(CultureInfo.InvariantCulture)).ToArray();

        // audit_log spans cooks: these profiles are the clause that keeps it to the person's own rows.
        return await db.Database.SqlQuery<long>($$"""
            WITH merges AS (
                SELECT id, (before ->> 'user_id')::bigint AS phone_user_id FROM audit_log
                WHERE action = {{CustomerProfileMerger.AuditAction}} AND entity = {{AuditEntity}} AND entity_id = ANY({{profileIds}})
                    AND before ->> 'user_id' IS NOT NULL)
            UPDATE audit_log entry
            SET before = entry.before || '{"user_id": null}'::jsonb, after = entry.after || '{"user_id": null}'::jsonb
            FROM merges WHERE entry.id = merges.id
            RETURNING merges.phone_user_id AS "Value"
            """).ToListAsync(cancellationToken);
    }

    /// <summary>Somebody who is more than a customer without owning a cook yet: an admin, or a person with a handover link open.</summary>
    private static async Task<bool> HasAnotherRoleAsync(
        PreppaDbContext db, long userId, DateTimeOffset now, CancellationToken cancellationToken) =>
        await db.AdminUsers.AnyAsync(admin => admin.UserId == userId, cancellationToken)
        || await db.RegistrationDrafts.AnyAsync(
            draft => draft.UserId == userId && draft.Step == RegistrationStep.HandoverPhone
                && db.Invites.Any(invite => invite.Id == draft.HandoverInviteId && invite.UsedAt == null && invite.ExpiresAt > now),
            cancellationToken);

    private static Task<int> BlankAsync(IQueryable<User> users, DateTimeOffset now, CancellationToken cancellationToken) =>
        users.ExecuteUpdateAsync(
            set => set.SetProperty(user => user.FirstName, ForgottenCustomer.Blank)
                .SetProperty(user => user.Username, (string?)null)
                .SetProperty(user => user.Phone, (string?)null)
                .SetProperty(user => user.TelegramUserId, (long?)null)
                .SetProperty(user => user.DeletedAt, user => user.DeletedAt ?? now),
            cancellationToken);

    /// <summary>What the bots wrote to the person's chat, sent or not, and the errors that name it.</summary>
    /// <param name="ownCooks">
    /// Null: from every bot. A cook or an admin still needs what the platform bot and their own cook's bot tell them, so from
    /// the other cooks' bots only.
    /// </param>
    private static async Task ForgetChatAsync(
        PreppaDbContext db, long chatId, IReadOnlyCollection<long>? ownCooks, CancellationToken cancellationToken)
    {
        var messages = db.OutboxMessages.Where(message => message.ChatId == chatId);
        var errors = db.BotErrors.IgnoreQueryFilters([TenantFilter.Name]).Where(error => error.ChatId == chatId);
        if (ownCooks is not null)
        {
            var otherBots = db.CookBots.IgnoreQueryFilters([TenantFilter.Name])
                .Where(bot => !ownCooks.Contains(bot.CookId))
                .Select(bot => bot.BotId);
            messages = messages.Where(message => otherBots.Contains(message.BotId));
            errors = errors.Where(error => otherBots.Contains(error.BotId));
        }

        await messages.ExecuteDeleteAsync(cancellationToken);
        await errors.ExecuteUpdateAsync(set => set.SetProperty(error => error.ChatId, (long?)null), cancellationToken);
    }

    private static IQueryable<User> Users(PreppaDbContext db) => db.Users.IgnoreQueryFilters([TenantFilter.Name]);

    private static IQueryable<CookCustomer> Profiles(PreppaDbContext db) => db.CookCustomers.IgnoreQueryFilters([TenantFilter.Name]);
}
