using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Auth;
using Preppa.Api.Cooks;
using Preppa.Domain.Platform;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Telegram.Bots;

namespace Preppa.Api.Admin;

/// <param name="ExpectedPhone">Optional "Oshpaz telefoni": only this person's own contact may take the cook.</param>
public sealed record CreateHandoverRequest(string? ExpectedPhone);

/// <param name="Link">The platform bot link with <c>start=h_&lt;token&gt;</c>: in this response only, never again.</param>
public sealed record HandoverLinkResponse(long InviteId, string Link, DateTimeOffset ExpiresAt);

public enum HandoverState
{
    /// <summary>No handover link, or the last one was revoked.</summary>
    None,

    Open,

    /// <summary>The last link was not used in time: a new one replaces it.</summary>
    Expired,

    Used,
}

/// <summary>
/// The cook card's "Topshirish" state. Never the token or the link; the expected phone is masked for support.
/// </summary>
public sealed record HandoverStateResponse(
    HandoverState State,
    long? InviteId,
    string? CreatedByName,
    DateTimeOffset? CreatedAt,
    DateTimeOffset? ExpiresAt,
    string? ExpectedPhone,
    DateTimeOffset? UsedAt,
    string? UsedByName,
    string? UsedByUsername);

/// <summary>
/// Cook handover PR2 (docs/superpowers/specs/2026-12-10-cook-handover.md §4 "Topshirish", §6): the owner makes a
/// one-time, 7-day <c>h_</c> link for an ownerless cook; the person who opens it and sends their own phone contact
/// becomes the owner (<c>CookRegistration.AcceptHandoverAsync</c>). One open link per cook: a new one replaces the
/// open (or expired) one in the same transaction. Revoking is <c>DELETE /api/admin/invites/{id}</c>.
/// </summary>
public static class CookHandoverEndpoints
{
    public static IEndpointRouteBuilder MapCookHandoverEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/admin/cooks/{id:long}/handover").RequireAuthorization(Policies.Admin);
        group.MapGet("", GetAsync);
        group.MapPost("", CreateAsync).RequireAuthorization(Policies.Owner);
        return endpoints;
    }

    /// <summary>The audit row of a handover link that went away: revoked by the owner or replaced by a new one.</summary>
    internal static AuditLogEntry Revoked(long actorUserId, long cookId, long inviteId, DateTimeOffset expiresAt, string reason, DateTimeOffset now) => new()
    {
        ActorType = AuditActorType.Owner,
        ActorUserId = actorUserId,
        CookId = cookId,
        Action = "cook.handover_revoked",
        Entity = "invites",
        EntityId = inviteId.ToString(CultureInfo.InvariantCulture),
        Before = JsonSerializer.Serialize(new { invite_id = inviteId, expires_at = expiresAt }),
        Reason = reason,
        CreatedAt = now,
    };

    private static async Task<Results<Ok<HandoverStateResponse>, NotFound>> GetAsync(
        long id, ClaimsPrincipal user, PreppaDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        if (!await db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).AnyAsync(cook => cook.Id == id, cancellationToken))
        {
            return TypedResults.NotFound();
        }

        var users = db.Users.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking();
        var last = await db.Invites.AsNoTracking()
            .Where(invite => invite.CookId == id && invite.Type == InviteType.CookHandover)
            .OrderByDescending(invite => invite.Id)
            .Select(invite => new
            {
                invite.Id,
                invite.CreatedAt,
                invite.ExpiresAt,
                invite.ExpectedPhone,
                invite.UsedAt,
                CreatedBy = users.Where(creator => creator.Id == invite.CreatedBy).Select(creator => creator.FirstName).FirstOrDefault(),
                UsedBy = users.Where(taker => taker.Id == invite.UsedBy)
                    .Select(taker => new { taker.FirstName, taker.Username })
                    .FirstOrDefault(),
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (last is null)
        {
            return TypedResults.Ok(new HandoverStateResponse(HandoverState.None, null, null, null, null, null, null, null, null));
        }

        var state = last.UsedAt is not null ? HandoverState.Used
            : last.ExpiresAt > time.GetUtcNow() ? HandoverState.Open
            : HandoverState.Expired;
        return TypedResults.Ok(new HandoverStateResponse(
            state,
            last.Id,
            last.CreatedBy,
            last.CreatedAt,
            last.ExpiresAt,
            PhoneMask.ForViewer(last.ExpectedPhone, PhoneMask.IsOwner(user)),
            last.UsedAt,
            last.UsedBy?.FirstName,
            last.UsedBy?.Username));
    }

    /// <summary>
    /// Cook row <c>FOR NO KEY UPDATE</c> first (an acceptance takes it too, before using its invite), so a new link and an
    /// acceptance, or two new links, run one at a time; it still lets a revoke's audit row check its <c>cook_id</c> key
    /// (no deadlock with a revoke of the old link). Then the old open link goes and the new one is written.
    /// </summary>
    private static async Task<Results<Ok<HandoverLinkResponse>, NotFound, ProblemHttpResult, ValidationProblem>> CreateAsync(
        long id,
        CreateHandoverRequest? request,
        ClaimsPrincipal user,
        PreppaDbContext db,
        PlatformBot platform,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        string? expectedPhone = null;
        if (!string.IsNullOrWhiteSpace(request?.ExpectedPhone) && !PhoneNumber.TryNormalize(request.ExpectedPhone, out expectedPhone))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["expectedPhone"] = ["A phone number, e.g. +998901234567."] });
        }

        string username;
        try
        {
            username = await platform.GetUsernameAsync(cancellationToken);
        }
        catch (BotCallFailedException)
        {
            return InviteEndpoints.TelegramDidNotAnswer();
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var hasOwner = await db.Database
            .SqlQuery<bool>($"SELECT owner_user_id IS NOT NULL AS \"Value\" FROM cooks WHERE id = {id} FOR NO KEY UPDATE")
            .ToListAsync(cancellationToken);
        if (hasOwner is not [var owned])
        {
            return TypedResults.NotFound();
        }

        if (owned)
        {
            return CookProblems.Conflict("cook_has_owner", "The cook already has an owner.");
        }

        var actor = user.GetUserId();

        // Microseconds, as PostgreSQL keeps them: the expiry in this response equals the one the card reads later.
        var now = time.GetUtcNow();
        now = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMicrosecond));
        // Each open link goes by a conditional delete, audited only when it removed the row: a revoke committed
        // meanwhile (another tab) just leaves nothing to delete, where removing a loaded entity would fail.
        var open = await db.Invites.AsNoTracking()
            .Where(invite => invite.CookId == id && invite.Type == InviteType.CookHandover && invite.UsedAt == null)
            .Select(invite => new { invite.Id, invite.ExpiresAt })
            .ToListAsync(cancellationToken);
        foreach (var old in open)
        {
            var deleted = await db.Invites
                .Where(invite => invite.Id == old.Id && invite.UsedAt == null)
                .ExecuteDeleteAsync(cancellationToken);
            if (deleted == 1)
            {
                db.AuditLog.Add(Revoked(actor, id, old.Id, old.ExpiresAt, "replaced", now));
            }
        }

        var invite = new Invite
        {
            Type = InviteType.CookHandover,
            Token = InviteEndpoints.NewToken(),
            CookId = id,
            ExpectedPhone = expectedPhone,
            CreatedBy = actor,
            ExpiresAt = now + InviteEndpoints.Lifetime,
            CreatedAt = now,
        };
        db.Invites.Add(invite);
        await db.SaveChangesAsync(cancellationToken);

        db.AuditLog.Add(new AuditLogEntry
        {
            ActorType = AuditActorType.Owner,
            ActorUserId = actor,
            CookId = id,
            Action = "cook.handover_created",
            Entity = "invites",
            EntityId = invite.Id.ToString(CultureInfo.InvariantCulture),

            // Never the token: the link is shown once, in this response.
            After = JsonSerializer.Serialize(new { invite_id = invite.Id, expires_at = invite.ExpiresAt, expected_phone = expectedPhone is not null }),
            CreatedAt = now,
        });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return TypedResults.Ok(new HandoverLinkResponse(invite.Id, InviteEndpoints.Link(username, InviteType.CookHandover, invite.Token), invite.ExpiresAt));
    }
}
