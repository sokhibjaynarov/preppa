using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Auth;
using Oshpazim.Domain.Cooks;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Cooks;

/// <param name="Linked">False after the bot was removed from the group (<see cref="BotRemovedAt"/> is set).</param>
public sealed record CookGroupResponse(
    long Id,
    long ChatId,
    string Title,
    int? MemberCount,
    GroupBotStatus BotStatus,
    bool Linked,
    DateTimeOffset LinkedAt,
    DateTimeOffset? BotRemovedAt);

public static class CookGroupEndpoints
{
    /// <summary><c>GET /api/cook/groups</c>: the cook's groups, linked first, newest first. A tenant query.</summary>
    public static IEndpointRouteBuilder MapCookGroupEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGroup("/api/cook").RequireCookTenant().MapGet("groups", async (OshpazimDbContext db, CancellationToken cancellationToken) =>
            TypedResults.Ok(await db.TgGroups
                .OrderBy(group => group.BotRemovedAt != null)
                .ThenByDescending(group => group.LinkedAt)
                .Select(group => new CookGroupResponse(
                    group.Id,
                    group.ChatId,
                    group.Title,
                    group.MemberCount,
                    group.BotStatus,
                    group.BotRemovedAt == null,
                    group.LinkedAt,
                    group.BotRemovedAt))
                .ToListAsync(cancellationToken)));
        return endpoints;
    }
}
