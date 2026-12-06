using System.Buffers.Text;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using System.Globalization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Auth;
using Oshpazim.Domain.Platform;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using Oshpazim.Infrastructure.Telegram.Bots;

namespace Oshpazim.Api.Admin;

public sealed record CreateInviteRequest(InviteType? Type);

/// <param name="Link">The platform bot link with <c>start=c_&lt;token&gt;</c> or <c>start=i_&lt;token&gt;</c>.</param>
public sealed record InviteResponse(long Id, InviteType Type, string Link, DateTimeOffset ExpiresAt);

/// <summary>An open invite for the owner's list. Never the token or the link.</summary>
public sealed record ActiveInviteDto(long Id, InviteType Type, string CreatedByName, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt);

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

    private static async Task<ActiveInviteList> ListAsync(OshpazimDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var rows = await (
                from invite in db.Invites.AsNoTracking()
                join creator in db.Users.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking() on invite.CreatedBy equals creator.Id
                where invite.UsedAt == null && invite.ExpiresAt > now
                orderby invite.CreatedAt descending, invite.Id descending
                select new ActiveInviteDto(invite.Id, invite.Type, creator.FirstName, invite.CreatedAt, invite.ExpiresAt))
            .ToListAsync(cancellationToken);
        return new ActiveInviteList(rows);
    }

    /// <summary>
    /// One conditional <c>DELETE … WHERE id AND used_at IS NULL</c> decides, against an acceptance's conditional UPDATE
    /// on the same row: exactly one wins, and 0 rows (used or unknown) is a 404. The earlier read only fills the audit
    /// row (type and expiry never change); the audit row commits with the delete, so a lost race writes nothing.
    /// </summary>
    private static async Task<Results<NoContent, NotFound>> RevokeAsync(
        long id, ClaimsPrincipal user, OshpazimDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var info = await db.Invites.AsNoTracking().Where(invite => invite.Id == id)
            .Select(invite => new { invite.Type, invite.ExpiresAt }).SingleOrDefaultAsync(cancellationToken);
        if (info is null || await db.Invites.Where(invite => invite.Id == id && invite.UsedAt == null).ExecuteDeleteAsync(cancellationToken) != 1)
        {
            return TypedResults.NotFound();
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

    private static async Task<Results<Ok<InviteResponse>, BadRequest>> CreateAsync(
        CreateInviteRequest request,
        ClaimsPrincipal user,
        OshpazimDbContext db,
        PlatformBot platform,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (request.Type is not { } type)
        {
            return TypedResults.BadRequest();
        }

        var now = time.GetUtcNow();
        var invite = new Invite
        {
            Type = type,

            // 22 characters of base64url: with the "c_" prefix well inside Telegram's 64-character start parameter.
            Token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(TokenBytes)),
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

        var prefix = type == InviteType.Cook ? "c_" : "i_";
        var link = $"https://t.me/{await platform.GetUsernameAsync(cancellationToken)}?start={prefix}{invite.Token}";
        return TypedResults.Ok(new InviteResponse(invite.Id, type, link, invite.ExpiresAt));
    }
}
