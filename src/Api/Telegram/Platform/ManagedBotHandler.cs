using System.Globalization;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Telegram.Provisioning;
using Oshpazim.Domain.Cooks;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using Oshpazim.Infrastructure.Telegram;
using Oshpazim.Infrastructure.Telegram.Bots;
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
    BotTokenRefresher tokens,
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
            await tokens.RefreshAsync(existing, username, cancellationToken);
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

        if (await tokens.FetchTokenAsync(botId, cancellationToken) is not { } token)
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
            // First "open the bot": the bot may write to the cook only after they press Start (SPEC "Oshpazga xabarlar
            // qaysi botdan"); then "add to a group".
            async (language, ct) => new InlineKeyboardMarkup(new[]
            {
                new[] { InlineKeyboardButton.WithUrl(await texts.GetAsync("cook.hint.button", language, cookId, ct), CookMessenger.StartLink(username)) },
                new[] { InlineKeyboardButton.WithUrl(await texts.GetAsync("platform.add_to_group_button", language, cookId, ct), groupLink) },
            }),
            cancellationToken,
            ("username", username));
    }

    private static string Base64UrlSecret() =>
        System.Buffers.Text.Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(WebhookSecretBytes));
}
