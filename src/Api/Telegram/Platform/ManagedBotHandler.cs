using System.Globalization;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Telegram.Provisioning;
using Preppa.Domain.Cooks;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Telegram;
using Preppa.Infrastructure.Telegram.Bots;
using Telegram.Bot.Types;
using Telegram.Bot.Types.ReplyMarkups;

namespace Preppa.Api.Telegram.Platform;

/// <summary>
/// The <c>managed_bot</c> update (SPEC "Oshpaz botini yaratish", steps 3, 4 and 7). Telegram sends it both when a bot
/// is created and when its token changes, and does not say which: a bot already in <c>cook_bots</c> gets its new
/// token; a new bot is linked only to the cook whose pending request its creator holds
/// (<see cref="BotCreationRequests"/>), otherwise it is left alone and the owners are warned. The token is fetched
/// with <c>getManagedBotToken</c> before the webhook's transaction (<see cref="PrepareAsync"/>), encrypted at once and
/// never logged. Platform code: no tenant; <see cref="HandleAsync"/> runs in the webhook's transaction.
/// </summary>
public sealed class ManagedBotHandler(
    PreppaDbContext db,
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

    /// <summary>
    /// What Telegram has to be asked, before the transaction: the token of a bot that is known or that an open request
    /// is waiting for. Null for a stranger's bot: its token is none of our business. Nothing is decided here;
    /// <see cref="HandleAsync"/> checks again under the bot's lock.
    /// </summary>
    public async Task<PreparedManagedBot?> PrepareAsync(ManagedBotUpdated update, CancellationToken cancellationToken)
    {
        var wanted = await db.CookBots.IgnoreQueryFilters([TenantFilter.Name]).AnyAsync(bot => bot.BotId == update.Bot.Id, cancellationToken)
            || await creationRequests.FindAsync(update.User.Id, update.Bot.Username ?? "", cancellationToken) is not null;
        return wanted ? new PreparedManagedBot(await tokens.FetchAsync(update.Bot.Id, cancellationToken)) : null;
    }

    public async Task HandleAsync(ManagedBotUpdated update, PreparedManagedBot? prepared, CancellationToken cancellationToken)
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
            if (TokenOf(prepared) is { } refreshed && !await tokens.StoreAsync(existing, refreshed, username, cancellationToken))
            {
                throw new BotTokenChangedException();
            }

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

        if (TokenOf(prepared) is not { } fetched)
        {
            return;
        }

        if (fetched.StoredBefore is not null)
        {
            throw new BotTokenChangedException();
        }

        await creationRequests.UseAsync(cookId, cancellationToken);
        var bot = new CookBot
        {
            CookId = cookId,
            BotId = botId,
            Username = username,
            TokenEncrypted = protector.Protect(botId, fetched.Token),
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

    /// <summary>The fetched token, or null when Telegram has none to give (final, logged by the fetch).</summary>
    /// <exception cref="BotTokenChangedException">None was asked for: the bot or its request appeared only since.</exception>
    private static FetchedToken? TokenOf(PreparedManagedBot? prepared) =>
        prepared is null ? throw new BotTokenChangedException() : prepared.Token;

    private static string Base64UrlSecret() =>
        System.Buffers.Text.Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(WebhookSecretBytes));
}

/// <summary>Telegram's answer about a managed bot, got before the webhook's transaction.</summary>
/// <param name="Token">Null when Telegram has no token to give (not our bot, or deleted).</param>
public sealed record PreparedManagedBot(FetchedToken? Token);

/// <summary>
/// The bot changed between the token's fetch and its lock (two <c>managed_bot</c> updates at once). Nothing is stored
/// and the webhook answers 500: Telegram delivers the update again, and its token is fetched anew.
/// </summary>
public sealed class BotTokenChangedException() : Exception("The managed bot changed while its token was being fetched.");
