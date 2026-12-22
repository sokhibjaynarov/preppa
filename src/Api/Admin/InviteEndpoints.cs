using System.Buffers.Text;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using System.Globalization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Auth;
using Preppa.Domain.Platform;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Telegram.Bots;

namespace Preppa.Api.Admin;

public sealed record CreateInviteRequest(InviteType? Type);

/// <param name="Link">The platform bot link with <c>start=c_&lt;token&gt;</c> or <c>start=i_&lt;token&gt;</c>.</param>
public sealed record InviteResponse(long Id, InviteType Type, string Link, DateTimeOffset ExpiresAt);

/// <summary>An open invite for the owner's list. Never the token or the link. A handover names its cook.</summary>
public sealed record ActiveInviteDto(
    long Id, InviteType Type, string CreatedByName, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt, long? CookId, string? CookName);

public sealed record ActiveInviteList(IReadOnlyList<ActiveInviteDto> Items);

public static class InviteEndpoints
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    private const int TokenBytes = 16;

    /// <summary>
    /// <c>POST /api/admin/invites</c>: owner only. A one-time platform bot link (SPEC "Oshpaz taklif qilish"):
    /// <c>cook</c> registers a cook (<c>source = invite</c>), <c>admin</c> adds a support admin.
    /// </summary>
    public static IEndpointRouteBuilder MapInviteEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/admin/invites").RequireAuthorization(Policies.Owner);
        group.MapPost("", CreateAsync);
        group.MapGet("", ListAsync);
        group.MapDelete("{id:long}", RevokeAsync);
        return endpoints;
    }

    private static async Task<ActiveInviteList> ListAsync(PreppaDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var cooks = db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking();
        var rows = await (
                from invite in db.Invites.AsNoTracking()
                join creator in db.Users.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking() on invite.CreatedBy equals creator.Id
                where invite.UsedAt == null && invite.ExpiresAt > now
                orderby invite.CreatedAt descending, invite.Id descending
                select new ActiveInviteDto(
                    invite.Id,
                    invite.Type,
                    creator.FirstName,
                    invite.CreatedAt,
                    invite.ExpiresAt,
                    invite.CookId,
                    cooks.Where(cook => cook.Id == invite.CookId).Select(cook => cook.DisplayName).FirstOrDefault()))
            .ToListAsync(cancellationToken);
        return new ActiveInviteList(rows);
    }

    /// <summary>
    /// One conditional <c>DELETE … WHERE id AND used_at IS NULL</c> decides, against an acceptance's conditional UPDATE
    /// on the same row: exactly one wins, and 0 rows (used or unknown) is a 404. The earlier read only fills the audit
    /// row (type and expiry never change); the audit row commits with the delete, so a lost race writes nothing.
    /// </summary>
    private static async Task<Results<NoContent, NotFound>> RevokeAsync(
        long id, ClaimsPrincipal user, PreppaDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var info = await db.Invites.AsNoTracking().Where(invite => invite.Id == id)
            .Select(invite => new { invite.Type, invite.ExpiresAt, invite.CookId }).SingleOrDefaultAsync(cancellationToken);
        if (info is null || await db.Invites.Where(invite => invite.Id == id && invite.UsedAt == null).ExecuteDeleteAsync(cancellationToken) != 1)
        {
            return TypedResults.NotFound();
        }

        if (info is { Type: InviteType.CookHandover, CookId: { } cookId })
        {
            db.AuditLog.Add(CookHandoverEndpoints.Revoked(user.GetUserId(), cookId, id, info.ExpiresAt, "revoked", time.GetUtcNow()));
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return TypedResults.NoContent();
        }

        db.AuditLog.Add(new AuditLogEntry
        {
            ActorType = AuditActorType.Owner,
            ActorUserId = user.GetUserId(),
            Action = "invite_revoked",
            Entity = "invites",
            EntityId = id.ToString(CultureInfo.InvariantCulture),
            Before = JsonSerializer.Serialize(new { type = info.Type.ToString().ToLowerInvariant(), expires_at = info.ExpiresAt }),
            CreatedAt = time.GetUtcNow(),
        });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<InviteResponse>, BadRequest, ProblemHttpResult>> CreateAsync(
        CreateInviteRequest request,
        ClaimsPrincipal user,
        PreppaDbContext db,
        PlatformBot platform,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        // A handover link belongs to its cook: POST /api/admin/cooks/{id}/handover.
        if (request.Type is not { } type || type == InviteType.CookHandover)
        {
            return TypedResults.BadRequest();
        }

        // First of all: an invite whose link nobody got to see would stay open for a week.
        string username;
        try
        {
            username = await platform.GetUsernameAsync(cancellationToken);
        }
        catch (BotCallFailedException)
        {
            return TelegramDidNotAnswer();
        }

        var now = time.GetUtcNow();
        var invite = new Invite
        {
            Type = type,
            Token = NewToken(),
            CreatedBy = user.GetUserId(),
            ExpiresAt = now + Lifetime,
            CreatedAt = now,
        };
        db.Invites.Add(invite);
        db.AuditLog.Add(new AuditLogEntry
        {
            ActorType = AuditActorType.Owner,
            ActorUserId = invite.CreatedBy,
            Action = "invite_created",
            Entity = "invites",
            After = JsonSerializer.Serialize(new { type = type.ToString().ToLowerInvariant(), expires_at = invite.ExpiresAt }),
            CreatedAt = now,
        });
        await db.SaveChangesAsync(cancellationToken);

        return TypedResults.Ok(new InviteResponse(invite.Id, type, Link(username, type, invite.Token), invite.ExpiresAt));
    }

    /// <summary>The platform bot's username is not known yet and Telegram does not tell it: nothing was written.</summary>
    internal static ProblemHttpResult TelegramDidNotAnswer() =>
        TypedResults.Problem(title: "Telegram did not answer.", statusCode: StatusCodes.Status502BadGateway);

    /// <summary>22 characters of base64url: with its prefix well inside Telegram's 64-character start parameter.</summary>
    internal static string NewToken() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(TokenBytes));

    /// <summary>The platform bot link: <c>c_</c> cook, <c>i_</c> admin, <c>h_</c> cook handover.</summary>
    internal static string Link(string platformUsername, InviteType type, string token)
    {
        var prefix = type switch
        {
            InviteType.Cook => "c_",
            InviteType.Admin => "i_",
            _ => "h_",
        };
        return $"https://t.me/{platformUsername}?start={prefix}{token}";
    }
}
