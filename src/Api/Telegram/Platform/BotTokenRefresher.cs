using Oshpazim.Api.Telegram.Provisioning;
using Oshpazim.Domain.Cooks;
using Oshpazim.Infrastructure.Telegram;
using Oshpazim.Infrastructure.Telegram.Bots;
using Telegram.Bot;

namespace Oshpazim.Api.Telegram.Platform;

/// <summary>
/// Fetching a managed bot's token (<c>getManagedBotToken</c>) and storing a new one on its cook bot, for the
/// <c>managed_bot</c> update and the owner's "Tokenni yangilash". The caller holds <see cref="BotSetup.LockAsync"/>
/// and the transaction. The token is encrypted at once and never logged.
/// </summary>
public sealed class BotTokenRefresher(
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
    /// The managed bot's token. A 4xx other than 429 (not the manager, bot deleted) is final and already in
    /// <c>bot_errors</c>: null. A 429 is waited out by the gateway; one longer than it waits, a 5xx or no answer throws
    /// <see cref="BotCallFailedException"/>.
    /// </summary>
    public async Task<string?> FetchTokenAsync(long botId, CancellationToken cancellationToken)
    {
        try
        {
            return await gateway.CallAsync(
                platform.Target,
                null,
                "getManagedBotToken",
                (client, ct) => client.GetManagedBotToken(botId, ct),
                cancellationToken);
        }
        catch (BotCallFailedException exception) when (exception.ErrorCode is >= 400 and < 500 and not 429)
        {
            logger.LogWarning("Managed bot {BotId}: token not available ({ErrorCode}).", botId, exception.ErrorCode);
            return null;
        }
    }

    /// <summary>
    /// A new token (SPEC step 7): stored, the cached client dropped, the webhook set again. False when Telegram has no
    /// token to give (nothing changed).
    /// </summary>
    public async Task<bool> RefreshAsync(CookBot bot, string? username, CancellationToken cancellationToken)
    {
        if (await FetchTokenAsync(bot.BotId, cancellationToken) is not { } token)
        {
            return false;
        }

        bot.TokenEncrypted = protector.Protect(bot.BotId, token);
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
