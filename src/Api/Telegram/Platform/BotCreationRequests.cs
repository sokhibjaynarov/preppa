using Microsoft.EntityFrameworkCore;
using Preppa.Domain.Cooks;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Telegram.Bots;

namespace Preppa.Api.Telegram.Platform;

/// <summary>
/// Pending "Botimni yaratish" requests (SPEC "Oshpaz botini yaratish" steps 2–4). Every time a link is given, a
/// request is written for the person it is given to; a <c>managed_bot</c> update links its bot only through one.
/// Platform code: no tenant.
/// </summary>
public sealed class BotCreationRequests(PreppaDbContext db, TimeProvider time)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    /// <summary>Writes one request per creator, all under one new suggested username, which it returns.</summary>
    public string Issue(long cookId, string displayName, IEnumerable<long> creatorTelegramIds)
    {
        var username = BotUsernames.Suggest(displayName);
        var now = time.GetUtcNow();
        foreach (var creator in creatorTelegramIds.Distinct())
        {
            db.BotCreationRequests.Add(new BotCreationRequest
            {
                CookId = cookId,
                CreatorTelegramId = creator,
                SuggestedUsername = username,
                ExpiresAt = now + Lifetime,
                CreatedAt = now,
            });
        }

        return username;
    }

    /// <summary>
    /// The cook a bot created by <paramref name="creatorTelegramId"/> belongs to: the only cook (without a bot) the
    /// creator holds an open request for, or, among several, the one whose suggested username the bot took. Null when
    /// there is no such request or the choice is ambiguous.
    /// </summary>
    public async Task<long?> FindAsync(long creatorTelegramId, string botUsername, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var cookBots = db.CookBots.IgnoreQueryFilters([TenantFilter.Name]).Linked();
        var open = await db.BotCreationRequests
            .IgnoreQueryFilters([TenantFilter.Name])
            .Where(request => request.CreatorTelegramId == creatorTelegramId
                && request.UsedAt == null
                && request.ExpiresAt > now
                && !cookBots.Any(bot => bot.CookId == request.CookId))
            .Select(request => new { request.CookId, request.SuggestedUsername })
            .ToListAsync(cancellationToken);

        var cooks = open.Select(request => request.CookId).Distinct().ToList();
        if (cooks.Count > 1)
        {
            cooks = open
                .Where(request => string.Equals(request.SuggestedUsername, botUsername, StringComparison.OrdinalIgnoreCase))
                .Select(request => request.CookId)
                .Distinct()
                .ToList();
        }

        return cooks.Count == 1 ? cooks[0] : null;
    }

    /// <summary>Uses up every open request of the cook: its bot is linked.</summary>
    public Task UseAsync(long cookId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        return db.BotCreationRequests
            .IgnoreQueryFilters([TenantFilter.Name])
            .Where(request => request.CookId == cookId && request.UsedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(request => request.UsedAt, now), cancellationToken);
    }
}
