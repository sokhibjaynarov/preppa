using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Auth;
using Preppa.Api.Telegram;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Telegram.Bots;

namespace Preppa.Api.Cooks;

public sealed record GroupLinkResponse(string Link);

public static class CookGroupLinkEndpoints
{
    /// <summary>
    /// <c>GET /api/cook/group-link</c>: the cook's <c>startgroup=g_&lt;token&gt;</c> link (created on first use);
    /// <c>POST /api/cook/group-link/rotate</c>: revokes the token and gives a new link. Groups already linked stay.
    /// </summary>
    public static IEndpointRouteBuilder MapCookGroupLinkEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/cook/group-link").RequireCookTenant();
        group.MapGet("", (ClaimsPrincipal user, PreppaDbContext db, GroupLinks links, CancellationToken cancellationToken) =>
            RespondAsync(user, db, links, rotate: false, cancellationToken));
        group.MapPost("rotate", (ClaimsPrincipal user, PreppaDbContext db, GroupLinks links, CancellationToken cancellationToken) =>
            RespondAsync(user, db, links, rotate: true, cancellationToken));
        return endpoints;
    }

    private static async Task<Results<Ok<GroupLinkResponse>, NotFound>> RespondAsync(
        ClaimsPrincipal user, PreppaDbContext db, GroupLinks links, bool rotate, CancellationToken cancellationToken)
    {
        var cookId = user.GetCookId();

        // A tenant query: the cook's own bot only.
        var botUsername = await db.CookBots.Linked().Select(bot => bot.Username).FirstOrDefaultAsync(cancellationToken);
        if (botUsername is null)
        {
            return TypedResults.NotFound();
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var token = rotate
            ? await links.RotateAsync(cookId, cancellationToken)
            : await links.ActiveTokenAsync(cookId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return TypedResults.Ok(new GroupLinkResponse(GroupLinks.Link(botUsername, token)));
    }
}
