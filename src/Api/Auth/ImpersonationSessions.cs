using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Preppa.Domain.Platform;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Telegram.Bots;

namespace Preppa.Api.Auth;

/// <summary>The Mini App's sign-in answer for an impersonation code: a cook token plus whose panel it opens.</summary>
/// <param name="UserId">The admin's <c>users.id</c>.</param>
public sealed record ImpersonationTokenResponse(
    string Token,
    DateTimeOffset ExpiresAt,
    long UserId,
    long CookId,
    string CookName,
    bool CanWrite,
    IReadOnlyList<string> Roles);

/// <summary>The live session behind an impersonation token (<see cref="ImpersonationSessions.FindLiveAsync"/>).</summary>
/// <param name="SessionId"><c>impersonation_sessions.id</c>.</param>
/// <param name="Reason">Why the admin opened it: written into every change row made in the session.</param>
public sealed record LiveImpersonation(long SessionId, string Reason);

/// <summary>
/// "Oshpaz nomidan kirish" (SPEC "Rollar, kirish va xavfsizlik"; step 14 plan decisions 1–5). An admin starts a session
/// with a reason (support: read-only; owner: read-only or writing); the Mini App exchanges the one-time code from the URL
/// fragment for a cook token, once and within <see cref="CodeLifetime"/>; the session ends after
/// <see cref="SessionLifetime"/>, at "Chiqish", or as soon as the admin leaves <c>admin_users</c> or their role changes
/// (plan decision 5): <see cref="FindLiveAsync"/> runs on every request. Only the code's SHA-256 is stored;
/// neither the code nor the token is ever logged. Start and end are audited here, writes by the cook panel gate.
/// </summary>
public sealed class ImpersonationSessions(PreppaDbContext db, JwtIssuer jwt, TimeProvider time)
{
    public static readonly TimeSpan SessionLifetime = TimeSpan.FromMinutes(30);

    public static readonly TimeSpan CodeLifetime = TimeSpan.FromSeconds(60);

    public const int MinReasonLength = 3;

    public const int MaxReasonLength = 500;

    public const string AuditEntity = "impersonation_session";

    private const int CodeBytes = 32;

    /// <summary>A code is 43 characters (base64url of <see cref="CodeBytes"/>); a longer string is not hashed at all.</summary>
    private const int MaxCodeLength = 64;

    /// <summary>
    /// Opens a session for admin <paramref name="adminUserId"/> (<c>users.id</c>, in <c>admin_users</c> with
    /// <paramref name="role"/>) and audits it in the same transaction. Null when there is no such admin or cook.
    /// </summary>
    /// <param name="reason">Already trimmed and <see cref="MinReasonLength"/>–<see cref="MaxReasonLength"/> long.</param>
    /// <returns>The one-time code and when the session ends.</returns>
    /// <exception cref="ArgumentException">A support admin asks for a writing session.</exception>
    public async Task<(string Code, DateTimeOffset ExpiresAt)?> StartAsync(
        long adminUserId, AdminRole role, long cookId, string reason, bool write, CancellationToken cancellationToken)
    {
        if (write && role != AdminRole.Owner)
        {
            throw new ArgumentException("Only an owner may write as the cook.", nameof(write));
        }

        var adminId = await db.AdminUsers.AsNoTracking()
            .Where(admin => admin.UserId == adminUserId && admin.Role == role)
            .Select(admin => (long?)admin.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (adminId is null
            || !await db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).AnyAsync(cook => cook.Id == cookId, cancellationToken))
        {
            return null;
        }

        var now = time.GetUtcNow();
        var code = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(CodeBytes));
        var session = new ImpersonationSession
        {
            AdminUserId = adminId.Value,
            CookId = cookId,
            AdminRole = role,
            Reason = reason,
            CanWrite = write,
            CodeHash = Hash(code),
            CodeExpiresAt = now + CodeLifetime,
            ExpiresAt = now + SessionLifetime,
            CreatedAt = now,
        };

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        db.ImpersonationSessions.Add(session);
        await db.SaveChangesAsync(cancellationToken);
        db.AuditLog.Add(Audit(
            "impersonation.start", role, adminUserId, session, reason,
            new JsonObject { ["mode"] = write ? "write" : "read", ["expiresAt"] = session.ExpiresAt }));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return (code, session.ExpiresAt);
    }

    /// <summary>
    /// The cook token for <paramref name="code"/>, or null when it is unknown, used, older than
    /// <see cref="CodeLifetime"/>, its session is over, or its admin may no longer open it. Compare-and-set on
    /// <c>code_used_at</c>: of two exchanges of one code, exactly one gets a token.
    /// </summary>
    public async Task<ImpersonationTokenResponse?> ExchangeAsync(string? code, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(code) || code.Length > MaxCodeLength)
        {
            return null;
        }

        var hash = Hash(code);
        var now = time.GetUtcNow();
        var admins = db.AdminUsers;
        var used = await db.ImpersonationSessions
            .Where(session => session.CodeHash == hash && session.CodeUsedAt == null && session.CodeExpiresAt > now
                && session.EndedAt == null && session.ExpiresAt > now
                && admins.Any(admin => admin.Id == session.AdminUserId && admin.Role == session.AdminRole
                    && (!session.CanWrite || admin.Role == AdminRole.Owner)))
            .ExecuteUpdateAsync(set => set.SetProperty(session => session.CodeUsedAt, now), cancellationToken);
        if (used == 0)
        {
            return null;
        }

        // Platform code with no tenant: the admin's user, the cook and their bot are read across cooks.
        var bots = db.CookBots.IgnoreQueryFilters([TenantFilter.Name]).Linked();
        var row = await (
                from session in db.ImpersonationSessions
                join admin in db.AdminUsers on session.AdminUserId equals admin.Id
                join user in db.Users.IgnoreQueryFilters([TenantFilter.Name]) on admin.UserId equals user.Id
                join cook in db.Cooks.IgnoreQueryFilters([TenantFilter.Name]) on session.CookId equals cook.Id
                where session.CodeHash == hash
                select new
                {
                    session.Id,
                    session.CookId,
                    session.CanWrite,
                    session.ExpiresAt,
                    admin.UserId,
                    admin.Role,
                    user.TelegramUserId,
                    cook.DisplayName,
                    BotId = bots.Where(bot => bot.CookId == session.CookId).Select(bot => (long?)bot.BotId).FirstOrDefault(),
                })
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var token = jwt.IssueImpersonation(
            row.UserId, row.TelegramUserId, row.Role, row.CookId, row.BotId, row.Id, row.CanWrite, row.ExpiresAt);
        return new ImpersonationTokenResponse(token.Token, token.ExpiresAt, row.UserId, row.CookId, row.DisplayName, row.CanWrite, [Roles.Cook]);
    }

    /// <summary>"Chiqish": ends the session now and audits it; false when it had already ended.</summary>
    public async Task<bool> EndAsync(long sessionId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var ended = await db.ImpersonationSessions
            .Where(session => session.Id == sessionId && session.EndedAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(session => session.EndedAt, now), cancellationToken);
        if (ended == 0)
        {
            return false;
        }

        var row = await (
                from session in db.ImpersonationSessions
                join admin in db.AdminUsers on session.AdminUserId equals admin.Id
                where session.Id == sessionId
                select new { Session = session, admin.UserId, admin.Role })
            .AsNoTracking()
            .SingleAsync(cancellationToken);
        db.AuditLog.Add(Audit("impersonation.end", row.Role, row.UserId, row.Session, reason: null, after: null));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    /// <summary>
    /// The session behind a token of session <paramref name="sessionId"/> held by <paramref name="userId"/> with role
    /// <paramref name="role"/>, or null when the token no longer works: the session must have been exchanged and not
    /// ended or expired, its admin must still be in <c>admin_users</c> as that user with that very role (any role change
    /// ends it), and a writing session's admin must be an owner.
    /// </summary>
    public Task<LiveImpersonation?> FindLiveAsync(long sessionId, long userId, AdminRole role, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        return (
                from session in db.ImpersonationSessions
                join admin in db.AdminUsers on session.AdminUserId equals admin.Id
                where session.Id == sessionId && admin.UserId == userId && admin.Role == role
                    && session.CodeUsedAt != null && session.EndedAt == null && session.ExpiresAt > now
                    && (!session.CanWrite || admin.Role == AdminRole.Owner)
                select new LiveImpersonation(session.Id, session.Reason))
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
    }

    private static string Hash(string code) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(code)));

    private AuditLogEntry Audit(
        string action, AdminRole role, long userId, ImpersonationSession session, string? reason, JsonObject? after) => new()
    {
        ActorType = role == AdminRole.Owner ? AuditActorType.Owner : AuditActorType.Support,
        ActorUserId = userId,
        CookId = session.CookId,
        ImpersonatingCookId = session.CookId,
        Action = action,
        Entity = AuditEntity,
        EntityId = session.Id.ToString(CultureInfo.InvariantCulture),
        After = after?.ToJsonString(),
        Reason = reason,
        CreatedAt = time.GetUtcNow(),
    };
}
