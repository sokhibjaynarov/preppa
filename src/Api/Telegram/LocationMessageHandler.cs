using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Telegram.Outbox;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;

namespace Oshpazim.Api.Telegram;

/// <summary>
/// The map fallback's second half (SPEC "Manzillar va xarita" → "Zaxira yo'l"): a location counts only when the sender
/// sent it themselves (not forwarded) in this bot's private chat while their request from this bot's Mini App is open.
/// Anything else is ignored. Coordinates are never logged.
/// </summary>
public sealed class LocationMessageHandler(
    OshpazimDbContext db,
    BotTexts texts,
    BotOutbox outbox,
    MiniAppLinks links,
    TimeProvider time,
    ILoggerFactory loggerFactory)
{
    private readonly ILogger _logger = loggerFactory.CreateLogger(BotWebhookEndpoints.LoggerCategory);

    public async Task HandleAsync(WebhookBot bot, Message message, CancellationToken cancellationToken)
    {
        if (message.Chat.Type != ChatType.Private || message.From is not { IsBot: false } from || message.Chat.Id != from.Id)
        {
            Ignore(bot, userId: null, "not the sender's private chat");
            return;
        }

        if (message.ForwardOrigin is not null)
        {
            Ignore(bot, userId: null, "forwarded");
            return;
        }

        // users has no cook_id; the webhook has no tenant and looks the sender up across cooks.
        var sender = await db.Users
            .IgnoreQueryFilters([TenantFilter.Name])
            .Where(user => user.TelegramUserId == from.Id && user.DeletedAt == null)
            .Select(user => new { user.Id, user.Language })
            .SingleOrDefaultAsync(cancellationToken);
        if (sender is null)
        {
            Ignore(bot, userId: null, "unknown Telegram user");
            return;
        }

        var location = message.Location!;
        var now = time.GetUtcNow();
        var updated = await db.LocationRequests
            .Where(request => request.UserId == sender.Id && request.BotId == bot.BotId
                && request.ReceivedAt == null && request.ExpiresAt > now)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(request => request.Lat, location.Latitude)
                    .SetProperty(request => request.Lng, location.Longitude)
                    .SetProperty(request => request.ReceivedAt, now),
                cancellationToken);
        if (updated == 0)
        {
            Ignore(bot, sender.Id, "no open location request");
            return;
        }

        outbox.Send(
            bot.BotId, from.Id, await texts.GetAsync("bot.location_received", sender.Language, bot.CookId, cancellationToken), new ReplyKeyboardRemove());
        if (links.IsConfigured)
        {
            outbox.Send(
                bot.BotId,
                from.Id,
                await texts.GetAsync("bot.location_return", sender.Language, bot.CookId, cancellationToken),
                new InlineKeyboardMarkup(InlineKeyboardButton.WithWebApp(
                    await texts.GetAsync("bot.location_return.button", sender.Language, bot.CookId, cancellationToken),
                    new WebAppInfo(links.For(bot.BotId, page: "location")))));
        }

        _logger.LogInformation("Bot webhook location for bot {BotId} received for user {UserId}.", bot.BotId, sender.Id);
    }

    private void Ignore(WebhookBot bot, long? userId, string reason) =>
        _logger.LogInformation("Bot webhook location for bot {BotId} (user {UserId}) ignored: {Reason}.", bot.BotId, userId, reason);
}
