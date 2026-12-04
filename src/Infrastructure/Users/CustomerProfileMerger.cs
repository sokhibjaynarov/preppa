using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Oshpazim.Domain.Platform;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Infrastructure.Users;

/// <param name="Merged">Phone profiles that now belong to the Telegram user.</param>
/// <param name="Skipped">Phone profiles left alone: the Telegram user already has a profile at that cook.</param>
public sealed record ProfileMergeResult(int Merged, int Skipped);

/// <summary>
/// Merges the profiles a cook added by phone into the Telegram user who verified that phone through that cook's bot
/// (SPEC "Mijoz profillari"). The phone is verified at every cook: a contact sent to one cook's bot never merges another
/// cook's phone profile; that happens when the person verifies through the other cook's bot.
/// This is the only process that changes <c>cook_customers.user_id</c>, so it is platform code: it runs in its own
/// DI scope, whose context has no tenant, and reads across cooks with the tenant filter ignored.
/// </summary>
public sealed class CustomerProfileMerger(
    IServiceScopeFactory scopeFactory,
    TimeProvider time,
    ILogger<CustomerProfileMerger> logger)
{
    public const string AuditAction = "customer.profile_merged";

    private const string AuditEntity = "cook_customer";

    /// <summary>
    /// In one transaction: locks the Telegram user's row, stores the verified phone on it, moves the profile(s) at
    /// <paramref name="cookId"/> of the active phone customers with that phone to it (one audit row each), and
    /// soft-deletes a phone customer once all its profiles have moved. If the Telegram user already has a profile at
    /// that cook, the phone profile is skipped: two profiles of one cook are joined by hand. A repeated call finds
    /// nothing left to move.
    /// </summary>
    /// <param name="userId">The Telegram user's <c>users.id</c> (the JWT <c>sub</c>), not the Telegram id.</param>
    /// <param name="phoneE164">A verified phone already in E.164 (<c>PhoneNumber.TryNormalizeInternational</c>).</param>
    /// <param name="cookId">The cook whose bot received the contact: only that cook's phone profiles merge.</param>
    public async Task<ProfileMergeResult> MergeAsync(long userId, string phoneE164, long cookId, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Serializes merges for one person. users has no cook_id, so there is no tenant clause to add.
        var locked = await db.Database.SqlQuery<long>($"""
            SELECT id AS "Value" FROM users
            WHERE id = {userId} AND telegram_user_id IS NOT NULL AND deleted_at IS NULL
            FOR UPDATE
            """).ToListAsync(cancellationToken);
        if (locked.Count == 0)
        {
            throw new InvalidOperationException($"User {userId} is not an active Telegram user.");
        }

        await db.Users
            .IgnoreQueryFilters([TenantFilter.Name])
            .Where(user => user.Id == userId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(user => user.Phone, phoneE164), cancellationToken);

        var phoneProfiles = await db.CookCustomers
            .IgnoreQueryFilters([TenantFilter.Name])
            .AsNoTracking()
            .Where(profile => profile.CookId == cookId
                && profile.User.TelegramUserId == null
                && profile.User.DeletedAt == null
                && profile.User.Phone == phoneE164)
            .OrderBy(profile => profile.Id)
            .Select(profile => new { profile.Id, profile.CookId, profile.UserId })
            .ToListAsync(cancellationToken);

        var cooksWithProfile = (await db.CookCustomers
                .IgnoreQueryFilters([TenantFilter.Name])
                .Where(profile => profile.UserId == userId)
                .Select(profile => profile.CookId)
                .ToListAsync(cancellationToken))
            .ToHashSet();

        var merged = 0;
        var skipped = 0;
        var mergedPhoneUsers = new HashSet<long>();
        foreach (var profile in phoneProfiles)
        {
            if (cooksWithProfile.Contains(profile.CookId))
            {
                skipped++;
                continue;
            }

            // Compare-and-set on the old owner: a profile another merge moved meanwhile is left alone.
            var moved = await db.CookCustomers
                .IgnoreQueryFilters([TenantFilter.Name])
                .Where(row => row.Id == profile.Id && row.CookId == profile.CookId && row.UserId == profile.UserId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.UserId, userId), cancellationToken);
            if (moved == 0)
            {
                continue;
            }

            merged++;
            cooksWithProfile.Add(profile.CookId);
            mergedPhoneUsers.Add(profile.UserId);
            db.AuditLog.Add(new AuditLogEntry
            {
                ActorType = AuditActorType.System,
                CookId = profile.CookId,
                Action = AuditAction,
                Entity = AuditEntity,
                EntityId = profile.Id.ToString(CultureInfo.InvariantCulture),
                Before = UserIdJson(profile.UserId),
                After = UserIdJson(userId),
            });
        }

        await db.SaveChangesAsync(cancellationToken);

        // A phone customer with no profile left has become the Telegram user.
        if (mergedPhoneUsers.Count > 0)
        {
            var deletedAt = time.GetUtcNow();
            await db.Users
                .IgnoreQueryFilters([TenantFilter.Name])
                .Where(user => mergedPhoneUsers.Contains(user.Id) && user.DeletedAt == null && !user.CustomerProfiles.Any())
                .ExecuteUpdateAsync(setters => setters.SetProperty(user => user.DeletedAt, deletedAt), cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);

        logger.LogInformation(
            "Phone profiles of user {UserId}: {Merged} merged, {Skipped} skipped.", userId, merged, skipped);
        return new ProfileMergeResult(merged, skipped);
    }

    private static string UserIdJson(long userId) =>
        JsonSerializer.Serialize(new Dictionary<string, long> { ["user_id"] = userId });
}
