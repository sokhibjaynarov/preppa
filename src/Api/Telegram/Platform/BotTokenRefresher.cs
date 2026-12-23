using Microsoft.EntityFrameworkCore;
using Preppa.Api.Telegram.Provisioning;
using Preppa.Domain.Cooks;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Telegram;
using Preppa.Infrastructure.Telegram.Bots;
using Telegram.Bot;

namespace Preppa.Api.Telegram.Platform;

/// <summary>A token as Telegram gave it, and the stored (encrypted) one it was asked for over: null for a new bot.</summary>
public sealed record FetchedToken(string Token, byte[]? StoredBefore);

/// <summary>
/// Fetching a managed bot's token (<c>getManagedBotToken</c>) and storing a new one on its cook bot, for the
/// <c>managed_bot</c> update and the owner's "Tokenni yangilash". Two steps, because Telegram may take a minute to
/// answer: <see cref="FetchAsync"/> before the caller's transaction, <see cref="StoreAsync"/> inside it, under
/// <see cref="BotSetup.LockAsync"/>. The token is encrypted at once and never logged.
/// </summary>
public sealed class BotTokenRefresher(
    PreppaDbContext db,
    BotGateway gateway,
    BotClients clients,
    PlatformBot platform,
    IBotTokenProtector protector,
    BotSetup setup,
    AfterCommit afterCommit,
    ProvisioningSignal provisioning,
    ILogger<BotTokenRefresher> logger)
{
    /// <summary>
    /// The managed bot's token; call it outside a transaction. A 4xx other than 429 (not the manager, bot deleted) is
    /// final and already in <c>bot_errors</c>: null. A 429 is waited out by the gateway; one longer than it waits, a 5xx
    /// or no answer throws <see cref="BotCallFailedException"/>.
    /// </summary>
    public async Task<FetchedToken?> FetchAsync(long botId, CancellationToken cancellationToken)
    {
        var storedBefore = await db.CookBots
            .IgnoreQueryFilters([TenantFilter.Name])
            .Where(bot => bot.BotId == botId)
            .Select(bot => bot.TokenEncrypted)
            .SingleOrDefaultAsync(cancellationToken);
        try
        {
            var token = await gateway.CallAsync(
                platform.Target,
                null,
                "getManagedBotToken",
                (client, ct) => client.GetManagedBotToken(botId, ct),
                cancellationToken);
            return new FetchedToken(token, storedBefore);
        }
        catch (BotCallFailedException exception) when (exception.ErrorCode is >= 400 and < 500 and not 429)
        {
            logger.LogWarning("Managed bot {BotId}: token not available ({ErrorCode}).", botId, exception.ErrorCode);
            return null;
        }
    }

    /// <summary>
    /// A new token (SPEC step 7): stored, the cached client dropped, the webhook set again. False (nothing changed) when
    /// another one was stored since this one was fetched: this one may be the older of the two.
    /// </summary>
    public async Task<bool> StoreAsync(CookBot bot, FetchedToken fetched, string? username, CancellationToken cancellationToken)
    {
        if (fetched.StoredBefore is not { } before || !before.AsSpan().SequenceEqual(bot.TokenEncrypted))
        {
            return false;
        }

        bot.TokenEncrypted = protector.Protect(bot.BotId, fetched.Token);
        if (!string.IsNullOrEmpty(username))
        {
            bot.Username = username;
        }

        // A new valid token revives a revoked bot; a bot disabled on purpose stays disabled.
        if (bot.Status == CookBotStatus.TokenRevoked)
        {
            bot.Status = CookBotStatus.Active;
        }

        await setup.OpenAsync(bot, [BotSetupStepKind.Webhook], cancellationToken);

        var botId = bot.BotId;
        afterCommit.Add(() => clients.Invalidate(botId));
        afterCommit.Add(provisioning.Notify);
        logger.LogInformation("Managed bot {BotId} of cook {CookId}: token refreshed.", bot.BotId, bot.CookId);
        return true;
    }
}
