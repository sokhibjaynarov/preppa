using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Store;
using Preppa.Api.Telegram.Outbox;
using Preppa.Api.Telegram.Platform;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Telegram.Bots;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;
using TelegramUser = Telegram.Bot.Types.User;

namespace Preppa.Api.Telegram.CookBots;

/// <summary>
/// Updates of a cook's bot: the phone contact (step 3), group membership (<c>my_chat_member</c>, group →
/// supergroup), and the private-chat commands <c>/start</c> (with <c>m_&lt;menuId&gt;</c> or
/// <c>m_&lt;menuId&gt;_g_&lt;groupRef&gt;</c>), <c>/menu</c>, <c>/orders</c>, <c>/language</c> (with its <c>lang:</c> buttons,
/// <see cref="BotLanguage"/>), <c>/help</c>. <c>/today</c> and <c>/summary</c>
/// come with the deadline summary (step 7). A private message from a customer, or Telegram's
/// <c>write_access_allowed</c> (the Mini App's <c>requestWriteAccess</c>), means the bot may message them:
/// <c>cook_customers.can_message</c>.
/// The cook (the cook owner's Telegram id, in the private chat) is told apart from customers (SPEC "Oshpazga xabarlar
/// qaysi botdan"): any private message, button or unblock of theirs records that the bot may write to them
/// (<c>cook_bots.cook_chat_access</c>, with their own command menu the first time), a block turns it off; their
/// <c>/start</c> gets the cook greeting, and <c>/today</c> and <c>/summary</c> answer them only.
/// </summary>
public sealed class CookBotUpdateHandler(
    PreppaDbContext db,
    PhoneContactHandler contacts,
    LocationMessageHandler locations,
    GroupMembershipHandler groups,
    BotTexts texts,
    BotOutbox outbox,
    MiniAppLinks links,
    GroupRefs groupRefs,
    SupportContact support,
    BotLanguage botLanguage,
    FollowUpCalls followUps,
    CookMessenger messenger,
    Deadlines.CookNotifications cookNotifications,
    TimeProvider time,
    ILogger<CookBotUpdateHandler> logger)
{
    /// <summary>The cook's own command menu in their chat: the customers' commands and the cook's two.</summary>
    public static readonly string[] CookChatCommands = ["start", "menu", "orders", "today", "summary", "language", "help"];

    public async Task HandleAsync(WebhookBot bot, Update update, CancellationToken cancellationToken)
    {
        var isCook = false;
        if (PrivateSender(update) is { } sender && await CookTelegramIdAsync(bot, cancellationToken) == sender.Id)
        {
            isCook = true;
            if (update.MyChatMember is { } member)
            {
                // A private chat's membership changes only when the person blocks or unblocks the bot.
                await SetAccessAsync(bot, sender, member.NewChatMember.Status != ChatMemberStatus.Kicked, cancellationToken);
                return;
            }

            await SetAccessAsync(bot, sender, true, cancellationToken);
        }

        switch (update)
        {
            case { Message: { Contact: not null } message }:
                await contacts.HandleAsync(bot, message, cancellationToken);
                break;

            case { Message: { Location: not null } message }:
                await locations.HandleAsync(bot, message, cancellationToken);
                break;

            case { Message: { MigrateToChatId: long newChatId } message }:
                await groups.MigrateAsync(bot, message.Chat.Id, newChatId, cancellationToken);
                break;

            case { CallbackQuery: { Data: { } data, From: { IsBot: false } from } query }:
                followUps.AnswerCallback(bot.Target, query.Id);
                if (BotLanguage.TryParse(data, out var picked, out _))
                {
                    await botLanguage.SaveAsync(from, picked, cancellationToken);
                    await ReplyAsync(bot, from, "bot.language_saved", button: null, url: null, cancellationToken);
                    if (isCook)
                    {
                        await QueueCommandsAsync(bot, from, cancellationToken);
                    }
                }

                break;

            case { MyChatMember: { } membership }:
                await groups.HandleAsync(bot, membership, cancellationToken);
                break;

            case { Message: { Text: { } text, Chat.Type: ChatType.Group or ChatType.Supergroup } message }
                when PlatformUpdateHandler.ParseCommand(text) is ("/start", var payload) && payload.StartsWith(GroupLinks.PayloadPrefix, StringComparison.Ordinal):
                await groups.LinkAsync(bot, message, payload, cancellationToken);
                break;

            case { Message: { WriteAccessAllowed: not null, From: { IsBot: false } from, Chat.Type: ChatType.Private } }:
                await CustomerMessaging.SetAsync(db, bot.CookId, from.Id, canMessage: true, cancellationToken);
                break;

            case { Message: { Text: { } text, From: { IsBot: false } from, Chat.Type: ChatType.Private } }:
                await CustomerMessaging.SetAsync(db, bot.CookId, from.Id, canMessage: true, cancellationToken);
                await HandleCommandAsync(bot, from, text, isCook, cancellationToken);
                break;

            default:
                logger.LogDebug(
                    "Bot webhook update {UpdateId} for bot {BotId} ignored: kind {Kind} is not handled.",
                    update.Id,
                    bot.BotId,
                    update.Type);
                break;
        }
    }

    private async Task HandleCommandAsync(WebhookBot bot, TelegramUser from, string text, bool isCook, CancellationToken cancellationToken)
    {
        var (command, payload) = PlatformUpdateHandler.ParseCommand(text);
        switch (command)
        {
            case "/start" when isCook && (payload is ("" or CookMessenger.StartPayload) || payload.StartsWith(StoreCarts.PayloadPrefix, StringComparison.Ordinal)):
                await ReplyAsync(bot, from, "bot.cook_welcome", "bot.cook_panel_button", links.For(bot.BotId), cancellationToken);
                break;

            case "/today" or "/summary" when isCook:
                if (await messenger.ChatAsync(bot.CookId, cancellationToken) is { } chat)
                {
                    await (command == "/today"
                        ? cookNotifications.TodayAsync(bot.CookId, chat, cancellationToken)
                        : cookNotifications.CurrentSummaryAsync(bot.CookId, chat, cancellationToken));
                }

                break;

            case "/start" when await WebCartAsync(bot, payload, cancellationToken) is { } cart:
                await ReplyAsync(bot, from, "bot.web_cart", "bot.web_cart_button", links.For(bot.BotId, webCart: cart), cancellationToken);
                break;

            case "/start":
            case "/menu":
                var (menuId, groupRef) = ParseMenuPayload(payload);
                await ReplyAsync(
                    bot, from, "bot.start", "bot.open_menu_button", links.For(bot.BotId, menuId, groupRef: groupRef), cancellationToken);
                break;

            case "/orders":
                await ReplyAsync(bot, from, "bot.orders", "bot.orders_button", links.For(bot.BotId, page: "orders"), cancellationToken);
                break;

            case "/help":
                await ReplyAsync(bot, from, "bot.help", button: null, url: null, cancellationToken, ("support", await support.GetAsync(cancellationToken)));
                break;

            case "/language":
                var language = await LanguageAsync(from, cancellationToken);
                outbox.Send(
                    bot.BotId,
                    from.Id,
                    await texts.GetAsync("bot.language_prompt", language, bot.CookId, cancellationToken),
                    new InlineKeyboardMarkup(await botLanguage.ButtonsAsync(language, bot.CookId, cancellationToken)));
                break;

            default:
                logger.LogDebug("Bot {BotId} message from {TelegramId} ignored: not a command.", bot.BotId, from.Id);
                break;
        }
    }

    /// <summary>The token of <c>w_&lt;token&gt;</c> when it is a live cart of this bot's cook; else null: an ordinary start.</summary>
    private async Task<string?> WebCartAsync(WebhookBot bot, string payload, CancellationToken cancellationToken)
    {
        if (!payload.StartsWith(StoreCarts.PayloadPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        var token = payload[StoreCarts.PayloadPrefix.Length..];
        var now = time.GetUtcNow();
        return await db.WebCarts.IgnoreQueryFilters([TenantFilter.Name])
            .AnyAsync(cart => cart.CookId == bot.CookId && cart.Token == token && cart.ExpiresAt > now, cancellationToken)
                ? token
                : null;
    }

    /// <summary>
    /// <c>m_&lt;menuId&gt;</c>, optionally followed by <c>_g_&lt;groupRef&gt;</c> (the group post's two-click path). A group
    /// ref with a wrong signature is dropped: the Mini App then offers no address list.
    /// </summary>
    private (long? MenuId, string? GroupRef) ParseMenuPayload(string payload)
    {
        if (!payload.StartsWith("m_", StringComparison.Ordinal))
        {
            return (null, null);
        }

        var rest = payload[2..];
        var groupAt = rest.IndexOf("_g_", StringComparison.Ordinal);
        var menuPart = groupAt < 0 ? rest : rest[..groupAt];
        if (!long.TryParse(menuPart, NumberStyles.None, CultureInfo.InvariantCulture, out var menuId))
        {
            return (null, null);
        }

        var groupRef = groupAt < 0 ? null : rest[(groupAt + 3)..];
        return (menuId, groupRefs.TryRead(groupRef, out _) ? groupRef : null);
    }

    /// <summary>A text with an optional Mini App button (<c>web_app</c> buttons work in private chats).</summary>
    private async Task ReplyAsync(
        WebhookBot bot,
        TelegramUser from,
        string textKey,
        string? button,
        string? url,
        CancellationToken cancellationToken,
        params (string Name, string Value)[] values)
    {
        var cookName = await db.Cooks
            .IgnoreQueryFilters([TenantFilter.Name])
            .Where(cook => cook.Id == bot.CookId)
            .Select(cook => cook.DisplayName)
            .SingleAsync(cancellationToken);
        var language = await LanguageAsync(from, cancellationToken);

        var text = await texts.GetAsync(textKey, language, bot.CookId, cancellationToken, [("name", cookName), .. values]);
        InlineKeyboardMarkup? markup = null;
        if (button is not null && url is not null && links.IsConfigured)
        {
            markup = new InlineKeyboardMarkup(InlineKeyboardButton.WithWebApp(
                await texts.GetAsync(button, language, bot.CookId, cancellationToken),
                new WebAppInfo(url)));
        }

        outbox.Send(bot.BotId, from.Id, text, markup);
    }

    /// <summary>The person behind a private-chat update (message, button, block or unblock), or null.</summary>
    private static TelegramUser? PrivateSender(Update update) => update switch
    {
        { Message: { From: { IsBot: false } from, Chat.Type: ChatType.Private } } => from,
        { CallbackQuery: { From: { IsBot: false } from, Message: null or { Chat.Type: ChatType.Private } } } => from,
        { MyChatMember: { From: { IsBot: false } from, Chat.Type: ChatType.Private } } => from,
        _ => null,
    };

    /// <summary>The Telegram id of the cook's owner (the one person this bot treats as the cook), or null.</summary>
    private Task<long?> CookTelegramIdAsync(WebhookBot bot, CancellationToken cancellationToken) =>
        (from cook in db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
         join user in db.Users.IgnoreQueryFilters([TenantFilter.Name]) on cook.OwnerUserId equals user.Id
         where cook.Id == bot.CookId && user.DeletedAt == null
         select user.TelegramUserId)
        .SingleOrDefaultAsync(cancellationToken);

    /// <summary>
    /// <c>cook_bots.cook_chat_access</c> on or off, in the webhook's transaction. Turned on for the first time (or again
    /// after a block), the cook's chat gets its command menu with <c>/today</c> and <c>/summary</c>.
    /// </summary>
    private async Task SetAccessAsync(WebhookBot bot, TelegramUser cook, bool access, CancellationToken cancellationToken)
    {
        // The owner read before was not locked: "Egasini bo'shatish" may have committed since. The cook row FOR SHARE
        // waits for a running release (FOR NO KEY UPDATE), and the owner read under it decides, so an old owner's
        // update never turns access back on for a cook they no longer own.
        if (access && !await StillOwnerAsync(bot, cook, cancellationToken))
        {
            return;
        }

        var now = time.GetUtcNow();
        var changed = await db.CookBots.IgnoreQueryFilters([TenantFilter.Name])
            .Where(row => row.BotId == bot.BotId && row.CookChatAccess != access)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.CookChatAccess, access).SetProperty(row => row.CookChatAccessAt, now), cancellationToken);
        if (changed > 0)
        {
            logger.LogInformation("Bot {BotId} of cook {CookId}: cook chat access {Access}.", bot.BotId, bot.CookId, access);
            if (access)
            {
                await QueueCommandsAsync(bot, cook, cancellationToken);
            }
        }
    }

    private async Task<bool> StillOwnerAsync(WebhookBot bot, TelegramUser cook, CancellationToken cancellationToken)
    {
        var owners = await db.Database.SqlQuery<long?>($"""
            SELECT u.telegram_user_id AS "Value"
            FROM cooks c JOIN users u ON u.id = c.owner_user_id AND u.deleted_at IS NULL
            WHERE c.id = {bot.CookId}
            FOR SHARE OF c
            """).ToListAsync(cancellationToken);
        return owners is [long owner] && owner == cook.Id;
    }

    /// <summary><see cref="CookChatCommands"/> in the cook's language, for the cook's chat only.</summary>
    private async Task QueueCommandsAsync(WebhookBot bot, TelegramUser cook, CancellationToken cancellationToken)
    {
        var language = await LanguageAsync(cook, cancellationToken);
        var commands = new List<BotCommand>();
        foreach (var command in CookChatCommands)
        {
            commands.Add(new BotCommand(command, await texts.GetAsync("cmd." + command, language, bot.CookId, cancellationToken)));
        }

        outbox.SetCommands(bot.BotId, cook.Id, commands);
    }

    /// <summary>The user's saved language, or Telegram's for someone not in <c>users</c> yet.</summary>
    private async Task<Language> LanguageAsync(TelegramUser from, CancellationToken cancellationToken) =>
        await db.Users
            .IgnoreQueryFilters([TenantFilter.Name])
            .Where(user => user.TelegramUserId == from.Id)
            .Select(user => (Language?)user.Language)
            .SingleOrDefaultAsync(cancellationToken)
        ?? BotTexts.LanguageOf(from.LanguageCode);
}
