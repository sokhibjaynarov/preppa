using System.Buffers.Text;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Oshpazim.Api.Auth;
using Oshpazim.Domain.Platform;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Telegram.Bots;

namespace Oshpazim.Api.Admin;

public sealed record CreateInviteRequest(InviteType? Type);

/// <param name="Link">The platform bot link with <c>start=c_&lt;token&gt;</c> or <c>start=i_&lt;token&gt;</c>.</param>
public sealed record InviteResponse(long Id, InviteType Type, string Link, DateTimeOffset ExpiresAt);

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
        endpoints.MapGroup("/api/admin")
            .RequireAuthorization(Policies.Admin)
            .MapPost("invites", CreateAsync)
            .RequireAuthorization(Policies.Owner);
        return endpoints;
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
