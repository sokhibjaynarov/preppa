using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Admin;
using Preppa.Domain.Analytics;
using Preppa.Domain.Cooks;
using Preppa.Domain.Platform;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Telegram.Auth;
using Preppa.Infrastructure.Users;
using Message = Telegram.Bot.Types.Message;
using TelegramUser = Telegram.Bot.Types.User;

namespace Preppa.Api.Telegram.Platform;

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

    /// <summary>An open <c>h_</c> link: the welcome naming the cook (<see cref="RegistrationResult.CookId"/>), then the phone.</summary>
    HandoverWelcome,

    /// <summary>The <c>h_</c> link is unknown, used, revoked or expired, or the cook got an owner meanwhile.</summary>
    HandoverInvalid,

    /// <summary>The person already owns a cook: the link stays open for the right person.</summary>
    HandoverHasCook,

    /// <summary>The owner set the cook's phone and this contact has another number: the link stays open.</summary>
    HandoverPhoneMismatch,

    /// <summary>The person took the cook (<see cref="RegistrationResult.CookId"/>), trial of <see cref="RegistrationResult.TrialDays"/>.</summary>
    HandedOver,
}

/// <param name="TrialDays">With <see cref="RegistrationState.HandedOver"/>: the trial that just started, from the settings.</param>
public sealed record RegistrationResult(RegistrationState State, long? CookId = null, int? TrialDays = null);

/// <summary>
/// Cook registration through the platform bot (SPEC "Oshpaz paneli" 1, "Buyruqlar"): "Men oshpazman" (or a
/// <c>c_</c> invite) → name → phone (the sender's own contact, <see cref="OwnContact"/>) → district → photo, which
/// creates the cook in its trial. Progress lives in <c>cook_registrations</c>. Platform code: no tenant. Runs in the
/// webhook's transaction and locks the user's row first, so two deliveries of the last step create one cook.
/// A handover link (<c>h_</c>, docs/superpowers/specs/2026-12-10-cook-handover.md) uses the same draft with one step,
/// <see cref="RegistrationStep.HandoverPhone"/>: the person's own contact makes them the owner of an admin-made cook.
/// </summary>
public sealed class CookRegistration(PreppaDbContext db, TelegramUserStore users, TimeProvider time)
{
    public const string InviteSource = "invite";

    public const int MaxDistrictLength = 64;

    private const string HandoverRejected = "cook.handover_rejected";

    /// <summary>The audit action of "Egasini bo'shatish" (<c>CookReleaseOwnerEndpoints</c>).</summary>
    internal const string OwnerChanged = "cook.owner_changed";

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
        if (draft is { Step: RegistrationStep.HandoverPhone })
        {
            // Registering a cook of their own instead of taking the one the link was for: the latest choice wins.
            db.RegistrationDrafts.Remove(draft);
            await db.SaveChangesAsync(cancellationToken);
            draft = null;
        }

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
        if (userId is not long id || await DraftAsync(id, cancellationToken) is not { } draft)
        {
            return null;
        }

        if (draft.Step != RegistrationStep.HandoverPhone)
        {
            return new RegistrationResult(Ask(draft.Step));
        }

        // The welcome again, while the link is still open.
        var invite = await HandoverInviteAsync(draft.HandoverInviteId, cancellationToken);
        if (invite is null || !invite.IsOpen(time.GetUtcNow()))
        {
            db.RegistrationDrafts.Remove(draft);
            await db.SaveChangesAsync(cancellationToken);
            return new RegistrationResult(RegistrationState.HandoverInvalid);
        }

        return new RegistrationResult(RegistrationState.HandoverWelcome, invite.CookId);
    }

    /// <summary>
    /// <c>/start h_&lt;token&gt;</c>: an open handover link puts the person at its phone step (an ordinary registration
    /// in progress gives way). Nothing is used up here: the link stays open until the contact.
    /// </summary>
    public async Task<RegistrationResult> StartHandoverAsync(TelegramUser from, string token, CancellationToken cancellationToken)
    {
        var userId = await LockUserAsync(from, cancellationToken);
        var now = time.GetUtcNow();
        var invite = await db.Invites.AsNoTracking()
            .Where(row => row.Token == token && row.Type == InviteType.CookHandover && row.UsedAt == null && row.ExpiresAt > now)
            .Select(row => new { row.Id, CookId = row.CookId!.Value })
            .SingleOrDefaultAsync(cancellationToken);
        if (invite is null)
        {
            return new RegistrationResult(RegistrationState.HandoverInvalid);
        }

        if (await OwnCookAsync(userId, cancellationToken) is not null)
        {
            await RejectAsync(userId, invite.CookId, invite.Id, now, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            return new RegistrationResult(RegistrationState.HandoverHasCook);
        }

        if (await DraftAsync(userId, cancellationToken) is { } old)
        {
            db.RegistrationDrafts.Remove(old);
            await db.SaveChangesAsync(cancellationToken);
        }

        db.RegistrationDrafts.Add(new RegistrationDraft
        {
            UserId = userId,
            Step = RegistrationStep.HandoverPhone,
            HandoverInviteId = invite.Id,
            CreatedAt = now,
        });
        await db.SaveChangesAsync(cancellationToken);
        return new RegistrationResult(RegistrationState.HandoverWelcome, invite.CookId);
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

            case RegistrationStep.Phone or RegistrationStep.HandoverPhone:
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

        if (draft.Step == RegistrationStep.HandoverPhone)
        {
            return await AcceptHandoverAsync(message, from, cancellationToken);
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
            TrialEndsAt = now.AddDays(await PlatformSettings.TrialDaysAsync(db, cancellationToken)),
            WorkDays = await PlatformSettings.DefaultWorkDaysAsync(db, cancellationToken),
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

    /// <summary>
    /// The contact at the handover step: only the sender's own (<see cref="OwnContact"/>), and the expected phone when the
    /// owner set one. Then, in the webhook's one transaction: the cook row <c>FOR NO KEY UPDATE</c> (still ownerless; it
    /// still lets a revoke's audit row check its <c>cook_id</c> key, so the two cannot deadlock), the link
    /// used by one conditional UPDATE (a revoke's conditional DELETE or another acceptance loses), the owner, phone and
    /// trial written, the audit row and <see cref="EventType.CookRegistered"/>. Two people or a revoke racing: one winner.
    /// Someone who already owns a cook is refused and the link stays open.
    /// </summary>
    private async Task<RegistrationResult> AcceptHandoverAsync(Message message, TelegramUser from, CancellationToken cancellationToken)
    {
        if (OwnContact.Check(message, out var phone) is not null)
        {
            return new RegistrationResult(RegistrationState.PhoneInvalid);
        }

        var userId = await LockUserAsync(from, cancellationToken);
        if (await DraftAsync(userId, cancellationToken) is not { Step: RegistrationStep.HandoverPhone } draft)
        {
            return new RegistrationResult(RegistrationState.HandoverInvalid);
        }

        var now = time.GetUtcNow();
        var invite = await HandoverInviteAsync(draft.HandoverInviteId, cancellationToken);
        if (invite is null || !invite.IsOpen(now))
        {
            return await DropAsync(draft, RegistrationState.HandoverInvalid, cancellationToken);
        }

        if (await OwnCookAsync(userId, cancellationToken) is not null)
        {
            await RejectAsync(userId, invite.CookId, invite.Id, now, cancellationToken);
            return await DropAsync(draft, RegistrationState.HandoverHasCook, cancellationToken);
        }

        if (invite.ExpectedPhone is { } expected && expected != phone)
        {
            return new RegistrationResult(RegistrationState.HandoverPhoneMismatch);
        }

        var owned = await db.Database
            .SqlQuery<bool>($"SELECT owner_user_id IS NOT NULL AS \"Value\" FROM cooks WHERE id = {invite.CookId} FOR NO KEY UPDATE")
            .ToListAsync(cancellationToken);
        if (owned is not [false])
        {
            return await DropAsync(draft, RegistrationState.HandoverInvalid, cancellationToken);
        }

        var used = await db.Invites
            .Where(row => row.Id == invite.Id && row.UsedAt == null && row.ExpiresAt > now)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.UsedBy, userId).SetProperty(row => row.UsedAt, now), cancellationToken);
        if (used != 1)
        {
            return await DropAsync(draft, RegistrationState.HandoverInvalid, cancellationToken);
        }

        var trialDays = await PlatformSettings.TrialDaysAsync(db, cancellationToken);
        var cook = await db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).SingleAsync(row => row.Id == invite.CookId, cancellationToken);
        cook.OwnerUserId = userId;
        cook.Phone = phone;

        // Taking the cook over is activity (the request tracker only sees the cook panel): "30 kun faolliksiz" must not
        // count the time the cook waited for its owner.
        cook.LastActiveAt = now;

        // A cook that had an owner before ("Egasini bo'shatish") keeps its status, trial and plan, and was registered
        // already. Otherwise the trial starts now (spec §1): an admin-made cook waited without one.
        var released = await db.AuditLog.IgnoreQueryFilters([TenantFilter.Name])
            .AnyAsync(entry => entry.CookId == cook.Id && entry.Action == OwnerChanged, cancellationToken);
        if (!released && cook.Status == CookStatus.Trial)
        {
            cook.TrialEndsAt = now.AddDays(trialDays);
        }

        db.RegistrationDrafts.Remove(draft);
        db.AuditLog.Add(new AuditLogEntry
        {
            ActorType = AuditActorType.Cook,
            ActorUserId = userId,
            CookId = cook.Id,
            Action = "cook.handover_accepted",
            Entity = "cook",
            EntityId = cook.Id.ToString(CultureInfo.InvariantCulture),
            Before = JsonSerializer.Serialize(new { owner_user_id = (long?)null }),
            After = JsonSerializer.Serialize(new { owner_user_id = userId, invite_id = invite.Id, trial_ends_at = cook.TrialEndsAt }),
            CreatedAt = now,
        });
        if (!released)
        {
            db.Events.Add(new AnalyticsEvent
            {
                CookId = cook.Id,
                UserId = userId,
                Type = EventType.CookRegistered,
                Payload = JsonSerializer.Serialize(new { source = cook.Source, handover = true }),
                CreatedAt = now,
            });
        }

        await db.SaveChangesAsync(cancellationToken);
        return new RegistrationResult(RegistrationState.HandedOver, cook.Id, released ? null : trialDays);
    }

    private sealed record HandoverInvite(long Id, long CookId, string? ExpectedPhone, DateTimeOffset ExpiresAt, DateTimeOffset? UsedAt)
    {
        public bool IsOpen(DateTimeOffset now) => UsedAt is null && ExpiresAt > now;
    }

    private async Task<HandoverInvite?> HandoverInviteAsync(long? inviteId, CancellationToken cancellationToken) =>
        inviteId is not long id
            ? null
            : await db.Invites.AsNoTracking()
                .Where(row => row.Id == id && row.Type == InviteType.CookHandover)
                .Select(row => new HandoverInvite(row.Id, row.CookId!.Value, row.ExpectedPhone, row.ExpiresAt, row.UsedAt))
                .SingleOrDefaultAsync(cancellationToken);

    private async Task<RegistrationResult> DropAsync(RegistrationDraft draft, RegistrationState state, CancellationToken cancellationToken)
    {
        db.RegistrationDrafts.Remove(draft);
        await db.SaveChangesAsync(cancellationToken);
        return new RegistrationResult(state);
    }

    /// <summary>Audit only (spec §4): no owner alert, and the link is not used up.</summary>
    /// <summary>
    /// Audits a refusal once per person and link (the user row is locked): tapping the link again only repeats the reply.
    /// </summary>
    private async Task RejectAsync(long userId, long cookId, long inviteId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var entityId = inviteId.ToString(CultureInfo.InvariantCulture);
        if (await db.AuditLog.IgnoreQueryFilters([TenantFilter.Name]).AnyAsync(
                entry => entry.Action == HandoverRejected && entry.Entity == "invites" && entry.EntityId == entityId
                    && entry.ActorUserId == userId,
                cancellationToken))
        {
            return;
        }

        db.AuditLog.Add(new AuditLogEntry
        {
            ActorType = AuditActorType.Cook,
            ActorUserId = userId,
            CookId = cookId,
            Action = HandoverRejected,
            Entity = "invites",
            EntityId = inviteId.ToString(CultureInfo.InvariantCulture),
            After = JsonSerializer.Serialize(new { invite_id = inviteId }),
            Reason = "has_cook",
            CreatedAt = now,
        });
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

        // Anything but the contact at the handover step: "only your own number, with the button".
        RegistrationStep.HandoverPhone => RegistrationState.PhoneInvalid,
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
        // NO KEY: still one at a time per person, but an audit row or invite naming this user (FK KEY SHARE) does not
        // wait on it, so a person accepting their own link while revoking or replacing it cannot deadlock.
        await db.Database.ExecuteSqlAsync($"SELECT id FROM users WHERE id = {userId} FOR NO KEY UPDATE", cancellationToken);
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
}
