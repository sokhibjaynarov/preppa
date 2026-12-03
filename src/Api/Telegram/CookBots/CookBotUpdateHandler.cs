using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Telegram.Outbox;
using Oshpazim.Api.Telegram.Platform;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;
using TelegramUser = Telegram.Bot.Types.User;

namespace Oshpazim.Api.Telegram.CookBots;

/// <summary>
/// Updates of a cook's bot: the phone contact (step 3), group membership (<c>my_chat_member</c>, group →
/// supergroup), and the private-chat commands <c>/start</c> (with <c>m_&lt;menuId&gt;</c>), <c>/menu</c>,
/// <c>/orders</c>, <c>/help</c>. <c>/today</c> and <c>/summary</c> come with the deadline summary (step 7).
/// </summary>
public sealed class CookBotUpdateHandler(
    OshpazimDbContext db,
    PhoneContactHandler contacts,
    GroupMembershipHandler groups,
    BotTexts texts,
    BotOutbox outbox,
    MiniAppLinks links,
    SupportContact support,
    ILogger<CookBotUpdateHandler> logger)
{
    public async Task HandleAsync(WebhookBot bot, Update update, CancellationToken cancellationToken)
    {
        switch (update)
        {
            case { Message: { Contact: not null } message }:
                await contacts.HandleAsync(bot, message, cancellationToken);
                break;

            case { Message: { MigrateToChatId: long newChatId } message }:
                await groups.MigrateAsync(bot, message.Chat.Id, newChatId, cancellationToken);
                break;

            case { MyChatMember: { } membership }:
                await groups.HandleAsync(bot, membership, cancellationToken);
                break;

            case { Message: { Text: { } text, Chat.Type: ChatType.Group or ChatType.Supergroup } message }
                when PlatformUpdateHandler.ParseCommand(text) is ("/start", var payload) && payload.StartsWith(GroupLinks.PayloadPrefix, StringComparison.Ordinal):
                await groups.LinkAsync(bot, message, payload, cancellationToken);
                break;

            case { Message: { Text: { } text, From: { IsBot: false } from, Chat.Type: ChatType.Private } }:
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
                long? menuId = payload.StartsWith("m_", StringComparison.Ordinal)
                    && long.TryParse(payload.AsSpan(2), NumberStyles.None, CultureInfo.InvariantCulture, out var menu)
                        ? menu
                        : null;
                await ReplyAsync(bot, from, "bot.start", "bot.open_menu_button", links.For(bot.BotId, menuId), cancellationToken);
                break;

            case "/orders":
                await ReplyAsync(bot, from, "bot.orders", "bot.orders_button", links.For(bot.BotId, page: "orders"), cancellationToken);
                break;

            case "/help":
                await ReplyAsync(bot, from, "bot.help", button: null, url: null, cancellationToken, ("support", await support.GetAsync(cancellationToken)));
                break;

            default:
                logger.LogDebug("Bot {BotId} message from {TelegramId} ignored: not a command.", bot.BotId, from.Id);
                break;
        }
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
        var language = await db.Users
            .IgnoreQueryFilters([TenantFilter.Name])
            .Where(user => user.TelegramUserId == from.Id)
            .Select(user => (Language?)user.Language)
            .SingleOrDefaultAsync(cancellationToken)
            ?? BotTexts.LanguageOf(from.LanguageCode);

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
}
