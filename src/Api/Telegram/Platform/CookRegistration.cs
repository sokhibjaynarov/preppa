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
using Message = Telegram.Bot.Types.Message;
using TelegramUser = Telegram.Bot.Types.User;

namespace Oshpazim.Api.Telegram.Platform;

public enum AdminInviteOutcome
{
    Added,
    AlreadyAdmin,
    InvalidInvite,
}

/// <summary>What the registration needs from the user next, or how it ended.</summary>
public enum RegistrationState
{
    AskName,
    NameInvalid,
    AskPhone,
    PhoneInvalid,
    AskDistrict,
    DistrictInvalid,
    AskPhoto,
    PhotoInvalid,

    /// <summary>The cook was created by this call.</summary>
    Created,

    /// <summary>The user already owns a cook.</summary>
    Existing,

    /// <summary>The <c>c_</c> invite is unknown, of another type, used or expired.</summary>
    InvalidInvite,
}

public sealed record RegistrationResult(RegistrationState State, long? CookId = null);

/// <summary>
/// Cook registration through the platform bot (SPEC "Oshpaz paneli" 1, "Buyruqlar"): "Men oshpazman" (or a
/// <c>c_</c> invite) → name → phone (the sender's own contact, <see cref="OwnContact"/>) → district → photo, which
/// creates the cook in its trial. Progress lives in <c>cook_registrations</c>. Platform code: no tenant. Runs in the
/// webhook's transaction and locks the user's row first, so two deliveries of the last step create one cook.
/// </summary>
public sealed class CookRegistration(OshpazimDbContext db, TelegramUserStore users, TimeProvider time)
{
    public const string InviteSource = "invite";

    public const string TrialDaysSetting = "trial_days";

    public const int DefaultTrialDays = 14;

    public const int MaxDistrictLength = 64;

    /// <summary>"Men oshpazman" or a <c>c_</c> invite: starts (or resumes) the registration.</summary>
    public async Task<RegistrationResult> StartAsync(
        TelegramUser from, string? source, string? cookInviteToken, CancellationToken cancellationToken)
    {
        var userId = await LockUserAsync(from, cancellationToken);
        if (await OwnCookAsync(userId, cancellationToken) is long cookId)
        {
            return new RegistrationResult(RegistrationState.Existing, cookId);
        }

        if (cookInviteToken is not null && !await IsInviteOpenAsync(cookInviteToken, InviteType.Cook, cancellationToken))
        {
            return new RegistrationResult(RegistrationState.InvalidInvite);
        }

        var draft = await DraftAsync(userId, cancellationToken);
        if (draft is null)
        {
            draft = new RegistrationDraft { UserId = userId, Step = RegistrationStep.Name, CreatedAt = time.GetUtcNow() };
            db.RegistrationDrafts.Add(draft);
        }

        if (cookInviteToken is not null)
        {
            draft.InviteToken = cookInviteToken;
            draft.Source = InviteSource;
        }
        else if (draft.InviteToken is null)
        {
            draft.Source = source;
        }

        await db.SaveChangesAsync(cancellationToken);
        return new RegistrationResult(Ask(draft.Step));
    }

    /// <summary>The user's current question again (<c>/start</c> mid-registration), or null without a registration.</summary>
    public async Task<RegistrationResult?> CurrentAsync(TelegramUser from, CancellationToken cancellationToken)
    {
        var userId = await UserIdAsync(from.Id, cancellationToken);
        return userId is long id && await DraftAsync(id, cancellationToken) is { } draft ? new RegistrationResult(Ask(draft.Step)) : null;
    }

    /// <summary>A text message: the name or the district. Null when the user has no registration.</summary>
    public async Task<RegistrationResult?> TextAsync(TelegramUser from, string text, CancellationToken cancellationToken)
    {
        if (await DraftOfAsync(from, cancellationToken) is not { } draft)
        {
            return null;
        }

        var value = text.Trim();
        switch (draft.Step)
        {
            case RegistrationStep.Name:
                if (value.Length is 0 or > BotProfileLimits.Name)
                {
                    return new RegistrationResult(RegistrationState.NameInvalid);
                }

                draft.DisplayName = value;
                draft.Step = RegistrationStep.Phone;
                break;

            case RegistrationStep.District:
                if (value.Length is 0 or > MaxDistrictLength)
                {
                    return new RegistrationResult(RegistrationState.DistrictInvalid);
                }

                draft.District = value;
                draft.Step = RegistrationStep.Photo;
                break;

            case RegistrationStep.Phone:
                return new RegistrationResult(RegistrationState.PhoneInvalid);

            default:
                return new RegistrationResult(RegistrationState.PhotoInvalid);
        }

        await db.SaveChangesAsync(cancellationToken);
        return new RegistrationResult(Ask(draft.Step));
    }

    /// <summary>A contact message at the phone step: only the sender's own contact counts.</summary>
    public async Task<RegistrationResult?> ContactAsync(Message message, CancellationToken cancellationToken)
    {
        if (message.From is not { } from || await DraftOfAsync(from, cancellationToken) is not { } draft)
        {
            return null;
        }

        if (draft.Step != RegistrationStep.Phone)
        {
            return new RegistrationResult(Ask(draft.Step));
        }

        if (OwnContact.Check(message, out var phone) is not null)
        {
            return new RegistrationResult(RegistrationState.PhoneInvalid);
        }

        draft.Phone = phone;
        draft.Step = RegistrationStep.District;
        await db.SaveChangesAsync(cancellationToken);
        return new RegistrationResult(RegistrationState.AskDistrict);
    }

    /// <summary>A photo at the last step: creates the cook in its trial and ends the registration.</summary>
    public async Task<RegistrationResult?> PhotoAsync(TelegramUser from, string photoFileId, CancellationToken cancellationToken)
    {
        var userId = await LockUserAsync(from, cancellationToken);
        if (await OwnCookAsync(userId, cancellationToken) is long existing)
        {
            return new RegistrationResult(RegistrationState.Existing, existing);
        }

        if (await DraftAsync(userId, cancellationToken) is not { } draft)
        {
            return null;
        }

        if (draft.Step != RegistrationStep.Photo)
        {
            return new RegistrationResult(Ask(draft.Step));
        }

        var now = time.GetUtcNow();
        if (draft.InviteToken is { } invite && !await UseInviteAsync(invite, InviteType.Cook, userId, now, cancellationToken))
        {
            db.RegistrationDrafts.Remove(draft);
            await db.SaveChangesAsync(cancellationToken);
            return new RegistrationResult(RegistrationState.InvalidInvite);
        }

        var cook = new Cook
        {
            OwnerUserId = userId,
            DisplayName = draft.DisplayName!,
            Phone = draft.Phone,
            District = draft.District,
            PhotoFileId = photoFileId,
            Status = CookStatus.Trial,
            TrialEndsAt = now.AddDays(await TrialDaysAsync(cancellationToken)),
            Source = draft.Source,
            CreatedAt = now,
        };
        db.Cooks.Add(cook);
        db.RegistrationDrafts.Remove(draft);
        await db.SaveChangesAsync(cancellationToken);

        db.Events.Add(new AnalyticsEvent
        {
            CookId = cook.Id,
            UserId = userId,
            Type = EventType.CookRegistered,
            Payload = JsonSerializer.Serialize(new { source = cook.Source }),
            CreatedAt = now,
        });
        await db.SaveChangesAsync(cancellationToken);
        return new RegistrationResult(RegistrationState.Created, cook.Id);
    }

    /// <summary>An <c>i_</c> invite makes the user a support admin (owners are set up separately).</summary>
    public async Task<AdminInviteOutcome> AcceptAdminInviteAsync(
        TelegramUser from, string token, CancellationToken cancellationToken)
    {
        var userId = await LockUserAsync(from, cancellationToken);
        if (await db.AdminUsers.AnyAsync(admin => admin.UserId == userId, cancellationToken))
        {
            return AdminInviteOutcome.AlreadyAdmin;
        }

        var now = time.GetUtcNow();
        if (!await UseInviteAsync(token, InviteType.Admin, userId, now, cancellationToken))
        {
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
        return AdminInviteOutcome.Added;
    }

    public Task<long?> OwnCookOfAsync(long telegramUserId, CancellationToken cancellationToken) =>
        (from user in db.Users.IgnoreQueryFilters([TenantFilter.Name])
         join cook in db.Cooks.IgnoreQueryFilters([TenantFilter.Name]) on user.Id equals cook.OwnerUserId
         where user.TelegramUserId == telegramUserId
         orderby cook.Id
         select (long?)cook.Id).FirstOrDefaultAsync(cancellationToken);

    private static RegistrationState Ask(RegistrationStep step) => step switch
    {
        RegistrationStep.Name => RegistrationState.AskName,
        RegistrationStep.Phone => RegistrationState.AskPhone,
        RegistrationStep.District => RegistrationState.AskDistrict,
        _ => RegistrationState.AskPhoto,
    };

    private async Task<RegistrationDraft?> DraftOfAsync(TelegramUser from, CancellationToken cancellationToken) =>
        await UserIdAsync(from.Id, cancellationToken) is long userId ? await DraftAsync(userId, cancellationToken) : null;

    private Task<RegistrationDraft?> DraftAsync(long userId, CancellationToken cancellationToken) =>
        db.RegistrationDrafts.SingleOrDefaultAsync(draft => draft.UserId == userId, cancellationToken);

    private Task<long?> UserIdAsync(long telegramUserId, CancellationToken cancellationToken) =>
        db.Users.IgnoreQueryFilters([TenantFilter.Name])
            .Where(user => user.TelegramUserId == telegramUserId && user.DeletedAt == null)
            .Select(user => (long?)user.Id)
            .SingleOrDefaultAsync(cancellationToken);

    private Task<long?> OwnCookAsync(long userId, CancellationToken cancellationToken) =>
        db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
            .Where(cook => cook.OwnerUserId == userId)
            .OrderBy(cook => cook.Id)
            .Select(cook => (long?)cook.Id)
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>Upserts the user and locks the row: registrations and invites of one person run one at a time.</summary>
    private async Task<long> LockUserAsync(TelegramUser from, CancellationToken cancellationToken)
    {
        var userId = await users.UpsertAsync(
            new TelegramWebAppUser(from.Id, from.FirstName, from.LastName, from.Username, from.LanguageCode),
            cancellationToken);
        await db.Database.ExecuteSqlAsync($"SELECT id FROM users WHERE id = {userId} FOR UPDATE", cancellationToken);
        return userId;
    }

    private Task<bool> IsInviteOpenAsync(string token, InviteType type, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        return db.Invites.AnyAsync(
            invite => invite.Token == token && invite.Type == type && invite.UsedAt == null && invite.ExpiresAt > now,
            cancellationToken);
    }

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
