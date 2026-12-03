using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Cooks;
using Oshpazim.Infrastructure.Telegram;

namespace Oshpazim.Api.Auth;

/// <summary>
/// An active cook bot's decrypted token. A plain class, not a record: a record's generated <c>ToString</c>
/// would print the token if this object ever reached a log.
/// </summary>
public sealed class ActiveBotToken(long cookId, string token)
{
    public long CookId { get; } = cookId;

    /// <summary>The bot token. Never logged or returned by any API.</summary>
    public string Token { get; } = token;
}

/// <summary>
/// Steps shared by every endpoint that checks data a cook's bot signed (Mini App <c>initData</c>, a
/// <c>requestContact</c> response), so the fail-closed rules live in one place.
/// </summary>
public static class BotSignedData
{
    /// <summary>8 KB of signed data; a real <c>initData</c> or contact response is well under 2 KB.</summary>
    public const int MaxLength = 8192;

    /// <summary>
    /// The bot's token when the bot exists in <paramref name="bots"/> and is active, otherwise null. The caller picks
    /// the query: platform code passes one with the tenant filter ignored, a tenant endpoint its plain tenant query.
    /// An unknown and an inactive bot look the same to the caller, so its 401 does not say which bots exist.
    /// Logs carry the bot id only, never the token or the exception.
    /// </summary>
    /// <param name="operation">What is being checked, for the log line (<c>"Mini App login"</c>).</param>
    public static async Task<ActiveBotToken?> TryGetActiveBotTokenAsync(
        this IQueryable<CookBot> bots,
        long botId,
        IBotTokenProtector protector,
        ILogger logger,
        string operation,
        CancellationToken cancellationToken)
    {
        var bot = await bots
            .AsNoTracking()
            .Where(candidate => candidate.BotId == botId)
            .Select(candidate => new { candidate.CookId, candidate.TokenEncrypted, candidate.Status })
            .SingleOrDefaultAsync(cancellationToken);

        if (bot is null || bot.Status != CookBotStatus.Active)
        {
            logger.LogInformation("{Operation} rejected for bot {BotId}: unknown or inactive bot.", operation, botId);
            return null;
        }

        try
        {
            return new ActiveBotToken(bot.CookId, protector.Unprotect(botId, bot.TokenEncrypted));
        }
        catch (CryptographicException)
        {
            // Corrupt row or rotated key. Fail closed; Error reaches Sentry. No exception object: bot id only.
            logger.LogError("The token of bot {BotId} cannot be decrypted.", botId);
            return null;
        }
    }
}
