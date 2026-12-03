using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Analytics;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Platform;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using Oshpazim.Infrastructure.Telegram.Auth;
using Oshpazim.Infrastructure.Users;
using TelegramUser = Telegram.Bot.Types.User;

namespace Oshpazim.Api.Telegram.Platform;

public enum RegistrationOutcome
{
    /// <summary>A new cook was created.</summary>
    Created,

    /// <summary>The user already owns a cook; nothing changed (an invite is not used up).</summary>
    Existing,

    /// <summary>The invite is unknown, of another type, used or expired.</summary>
    InvalidInvite,
}

public sealed record RegistrationResult(RegistrationOutcome Outcome, long? CookId);

public enum AdminInviteOutcome
{
    Added,
    AlreadyAdmin,
    InvalidInvite,
}

/// <summary>
/// Cook registration and invites through the platform bot (SPEC "Buyruqlar": <c>/start</c> with <c>c_</c>,
/// <c>i_</c>, <c>src_</c>). Platform code: no tenant. Each change runs in one transaction that first locks the
/// user's row, so two taps of "register" (or two invites) by one person create one cook.
/// </summary>
public sealed class CookRegistration(OshpazimDbContext db, TelegramUserStore users, TimeProvider time)
{
    public const string InviteSource = "invite";

    public const string TrialDaysSetting = "trial_days";

    public const int DefaultTrialDays = 14;

    private const int MaxDisplayNameLength = 64;

    /// <param name="source">Where the cook came from (<c>src_</c>), or null.</param>
    /// <param name="cookInviteToken">The token of a <c>c_</c> invite, or null.</param>
    public async Task<RegistrationResult> RegisterAsync(
        TelegramUser from,
        string? source,
        string? cookInviteToken,
        CancellationToken cancellationToken)
    {
        var userId = await UpsertUserAsync(from, cancellationToken);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockUserAsync(userId, cancellationToken);

        var existing = await db.Cooks
            .IgnoreQueryFilters([TenantFilter.Name])
            .Where(cook => cook.OwnerUserId == userId)
            .OrderBy(cook => cook.Id)
            .Select(cook => (long?)cook.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (existing is long existingId)
        {
            await transaction.CommitAsync(cancellationToken);
            return new RegistrationResult(RegistrationOutcome.Existing, existingId);
        }

        var now = time.GetUtcNow();
        if (cookInviteToken is not null)
        {
            if (!await UseInviteAsync(cookInviteToken, InviteType.Cook, userId, now, cancellationToken))
            {
                await transaction.RollbackAsync(cancellationToken);
                return new RegistrationResult(RegistrationOutcome.InvalidInvite, null);
            }

            source = InviteSource;
        }

        var cook = new Cook
        {
            OwnerUserId = userId,
            DisplayName = DisplayName(from),
            Status = CookStatus.Trial,
            TrialEndsAt = now.AddDays(await TrialDaysAsync(cancellationToken)),
            Source = source,
            CreatedAt = now,
        };
        db.Cooks.Add(cook);
        await db.SaveChangesAsync(cancellationToken);

        cook.RequestedBotUsername = BotUsernames.Suggest(cook.DisplayName, cook.Id);
        db.Events.Add(new AnalyticsEvent
        {
            CookId = cook.Id,
            UserId = userId,
            Type = EventType.CookRegistered,
            Payload = JsonSerializer.Serialize(new { source }),
            CreatedAt = now,
        });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new RegistrationResult(RegistrationOutcome.Created, cook.Id);
    }

    /// <summary>An <c>i_</c> invite makes the user a support admin (owners are set up separately).</summary>
    public async Task<AdminInviteOutcome> AcceptAdminInviteAsync(
        TelegramUser from, string token, CancellationToken cancellationToken)
    {
        var userId = await UpsertUserAsync(from, cancellationToken);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockUserAsync(userId, cancellationToken);

        if (await db.AdminUsers.AnyAsync(admin => admin.UserId == userId, cancellationToken))
        {
            await transaction.CommitAsync(cancellationToken);
            return AdminInviteOutcome.AlreadyAdmin;
        }

        var now = time.GetUtcNow();
        if (!await UseInviteAsync(token, InviteType.Admin, userId, now, cancellationToken))
        {
            await transaction.RollbackAsync(cancellationToken);
            return AdminInviteOutcome.InvalidInvite;
        }

        db.AdminUsers.Add(new AdminUser { UserId = userId, Role = AdminRole.Support, CreatedAt = now });
        // The actor is the new support admin, accepting their own invite.
        db.AuditLog.Add(new AuditLogEntry
        {
            ActorType = AuditActorType.Support,
            ActorUserId = userId,
            Action = "admin_invite_accepted",
            Entity = "admin_users",
            EntityId = userId.ToString(CultureInfo.InvariantCulture),
            After = JsonSerializer.Serialize(new { role = "support" }),
            CreatedAt = now,
        });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return AdminInviteOutcome.Added;
    }

    public static string DisplayName(TelegramUser from)
    {
        var name = string.Join(' ', new[] { from.FirstName, from.LastName }.Where(part => !string.IsNullOrWhiteSpace(part))).Trim();
        if (name.Length == 0)
        {
            name = from.Username ?? "Oshpaz";
        }

        return name.Length > MaxDisplayNameLength ? name[..MaxDisplayNameLength] : name;
    }

    private Task<long> UpsertUserAsync(TelegramUser from, CancellationToken cancellationToken) =>
        users.UpsertAsync(
            new TelegramWebAppUser(from.Id, from.FirstName, from.LastName, from.Username, from.LanguageCode),
            cancellationToken);

    /// <summary>Serializes registrations and invites of one person.</summary>
    private Task LockUserAsync(long userId, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync($"SELECT id FROM users WHERE id = {userId} FOR UPDATE", cancellationToken);

    /// <summary>One atomic statement: a used, expired or other-type invite updates nothing.</summary>
    private async Task<bool> UseInviteAsync(
        string token, InviteType type, long userId, DateTimeOffset now, CancellationToken cancellationToken) =>
        await db.Invites
            .Where(invite => invite.Token == token && invite.Type == type && invite.UsedAt == null && invite.ExpiresAt > now)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(invite => invite.UsedBy, userId).SetProperty(invite => invite.UsedAt, now),
                cancellationToken) == 1;

    private async Task<int> TrialDaysAsync(CancellationToken cancellationToken)
    {
        var value = await db.Settings
            .Where(setting => setting.Key == TrialDaysSetting)
            .Select(setting => setting.Value)
            .SingleOrDefaultAsync(cancellationToken);
        return value is not null
            && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var days)
            && days is > 0 and <= 365
            ? days
            : DefaultTrialDays;
    }
}
