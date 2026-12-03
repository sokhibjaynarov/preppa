using System.Globalization;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Telegram.Provisioning;
using Oshpazim.Domain.Cooks;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using Oshpazim.Infrastructure.Telegram;
using Oshpazim.Infrastructure.Telegram.Bots;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.ReplyMarkups;

namespace Oshpazim.Api.Telegram.Platform;

/// <summary>
/// The <c>managed_bot</c> update (SPEC "Oshpaz botini yaratish", steps 3, 4 and 7). Telegram sends it both when a bot
/// is created and when its token changes, and does not say which: a bot already in <c>cook_bots</c> gets its new
/// token; a new bot is linked only to the cook whose pending request its creator holds
/// (<see cref="BotCreationRequests"/>), otherwise it is left alone and the owners are warned. The token is fetched
/// with <c>getManagedBotToken</c>, encrypted at once and never logged. Platform code: no tenant; runs in the
/// webhook's transaction.
/// </summary>
public sealed class ManagedBotHandler(
    OshpazimDbContext db,
    BotGateway gateway,
    BotClients clients,
    PlatformBot platform,
    IBotTokenProtector protector,
    BotCreationRequests creationRequests,
    BotSetup setup,
    GroupLinks groupLinks,
    PlatformAlerts alerts,
    BotTexts texts,
    AfterCommit afterCommit,
    ProvisioningSignal provisioning,
    TimeProvider time,
    ILogger<ManagedBotHandler> logger)
{
    private const int WebhookSecretBytes = 32;

    public async Task HandleAsync(ManagedBotUpdated update, CancellationToken cancellationToken)
    {
        var botId = update.Bot.Id;
        var username = update.Bot.Username ?? "";

        // One operation per bot at a time: a set-up run in progress finishes (and saves) before this one reads.
        await setup.LockAsync(botId, cancellationToken);

        var existing = await db.CookBots
            .IgnoreQueryFilters([TenantFilter.Name])
            .SingleOrDefaultAsync(bot => bot.BotId == botId, cancellationToken);
        if (existing is not null)
        {
            await RefreshTokenAsync(existing, username, cancellationToken);
            return;
        }

        if (await creationRequests.FindAsync(update.User.Id, username, cancellationToken) is not long cookId)
        {
            logger.LogWarning(
                "Managed bot {BotId} not linked: its creator {CreatorTelegramId} holds no matching open request.",
                botId,
                update.User.Id);
            await alerts.NotifyOwnersAsync(
                "owner.unmatched_bot",
                null,
                cancellationToken,
                ("username", username),
                ("creator", update.User.Id.ToString(CultureInfo.InvariantCulture)));
            return;
        }

        if (await FetchTokenAsync(botId, cancellationToken) is not { } token)
        {
            return;
        }

        await creationRequests.UseAsync(cookId, cancellationToken);
        var bot = new CookBot
        {
            CookId = cookId,
            BotId = botId,
            Username = username,
            TokenEncrypted = protector.Protect(botId, token),
            WebhookSecret = Base64UrlSecret(),
            Status = CookBotStatus.Active,
            CreatedAt = time.GetUtcNow(),
        };
        db.CookBots.Add(bot);
        await db.SaveChangesAsync(cancellationToken);
        await setup.OpenAsync(bot, BotSetup.AllSteps, cancellationToken);
        afterCommit.Add(provisioning.Notify);
        logger.LogInformation("Managed bot {BotId} linked to cook {CookId}.", botId, cookId);

        var groupLink = GroupLinks.Link(username, await groupLinks.ActiveTokenAsync(cookId, cancellationToken));
        await alerts.NotifyCookAsync(
            cookId,
            "platform.bot_ready",
            async (language, ct) => new InlineKeyboardMarkup(InlineKeyboardButton.WithUrl(
                await texts.GetAsync("platform.add_to_group_button", language, cookId, ct), groupLink)),
            cancellationToken,
            ("username", username));
    }

    /// <summary>A new token (SPEC step 7): stored, the cached client dropped, the webhook set again.</summary>
    private async Task RefreshTokenAsync(CookBot bot, string username, CancellationToken cancellationToken)
    {
        if (await FetchTokenAsync(bot.BotId, cancellationToken) is not { } token)
        {
            return;
        }

        bot.TokenEncrypted = protector.Protect(bot.BotId, token);
        if (username.Length > 0)
        {
            bot.Username = username;
        }

        bot.Status = CookBotStatus.Active;
        await setup.OpenAsync(bot, [BotSetupStepKind.Webhook], cancellationToken);

        var botId = bot.BotId;
        afterCommit.Add(() => clients.Invalidate(botId));
        afterCommit.Add(provisioning.Notify);
        logger.LogInformation("Managed bot {BotId} of cook {CookId}: token refreshed.", bot.BotId, bot.CookId);
    }

    /// <summary>
    /// The managed bot's token. A 4xx other than 429 (not the manager, bot deleted) is final and already in
    /// <c>bot_errors</c>: the update is dropped. A 429 is waited out by the gateway; one longer than it waits, a 5xx or
    /// no answer throws, so the transaction rolls back and Telegram redelivers the update.
    /// </summary>
    private async Task<string?> FetchTokenAsync(long botId, CancellationToken cancellationToken)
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

    private static string Base64UrlSecret() =>
        System.Buffers.Text.Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(WebhookSecretBytes));
}
