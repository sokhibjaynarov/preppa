using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Telegram.Outbox;
using Oshpazim.Api.Telegram.Platform;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using Oshpazim.Infrastructure.Telegram.Bots;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;
using TelegramUser = Telegram.Bot.Types.User;

namespace Oshpazim.Api.Telegram.CookBots;

/// <summary>
/// Updates of a cook's bot: the phone contact (step 3), group membership (<c>my_chat_member</c>, group →
/// supergroup), and the private-chat commands <c>/start</c> (with <c>m_&lt;menuId&gt;</c> or
/// <c>m_&lt;menuId&gt;_g_&lt;groupRef&gt;</c>), <c>/menu</c>, <c>/orders</c>, <c>/language</c> (with its <c>lang:</c> buttons,
/// <see cref="BotLanguage"/>), <c>/help</c>. <c>/today</c> and <c>/summary</c>
/// come with the deadline summary (step 7). A private message from a customer, or Telegram's
/// <c>write_access_allowed</c> (the Mini App's <c>requestWriteAccess</c>), means the bot may message them:
/// <c>cook_customers.can_message</c>.
/// </summary>
public sealed class CookBotUpdateHandler(
    OshpazimDbContext db,
    PhoneContactHandler contacts,
    LocationMessageHandler locations,
    GroupMembershipHandler groups,
    BotTexts texts,
    BotOutbox outbox,
    MiniAppLinks links,
    GroupRefs groupRefs,
    SupportContact support,
    BotLanguage botLanguage,
    BotGateway gateway,
    ILogger<CookBotUpdateHandler> logger)
{
    public async Task HandleAsync(WebhookBot bot, Update update, CancellationToken cancellationToken)
    {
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
                await AnswerAsync(bot, query.Id, cancellationToken);
                if (BotLanguage.TryParse(data, out var picked, out _))
                {
                    await botLanguage.SaveAsync(from, picked, cancellationToken);
                    await ReplyAsync(bot, from, "bot.language_saved", button: null, url: null, cancellationToken);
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
                await HandleCommandAsync(bot, from, text, cancellationToken);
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

    private async Task HandleCommandAsync(WebhookBot bot, TelegramUser from, string text, CancellationToken cancellationToken)
    {
        var (command, payload) = PlatformUpdateHandler.ParseCommand(text);
        switch (command)
        {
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

    /// <summary>The user's saved language, or Telegram's for someone not in <c>users</c> yet.</summary>
    private async Task<Language> LanguageAsync(TelegramUser from, CancellationToken cancellationToken) =>
        await db.Users
            .IgnoreQueryFilters([TenantFilter.Name])
            .Where(user => user.TelegramUserId == from.Id)
            .Select(user => (Language?)user.Language)
            .SingleOrDefaultAsync(cancellationToken)
        ?? BotTexts.LanguageOf(from.LanguageCode);

    /// <summary>Stops the button's spinner. Not part of the update's outcome, so it is sent directly, best effort.</summary>
    private async Task AnswerAsync(WebhookBot bot, string callbackQueryId, CancellationToken cancellationToken)
    {
        try
        {
            await gateway.CallAsync(
                bot.Target, null, "answerCallbackQuery", (client, ct) => client.AnswerCallbackQuery(callbackQueryId, cancellationToken: ct), cancellationToken);
        }
        catch (BotCallFailedException)
        {
            // Already in bot_errors.
        }
    }
}
