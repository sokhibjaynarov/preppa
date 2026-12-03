using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using Oshpazim.Infrastructure.Users;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace Oshpazim.Api.Telegram;

/// <summary>
/// Phone verification (SPEC "Mijoz profillari"): a contact message in the bot's private chat whose
/// <c>contact.user_id</c> equals <c>from.id</c> is the sender's own number, delivered by Telegram. It counts only
/// while the sender has a pending request started from this bot's Mini App (<c>POST /api/customer/phone</c>).
/// </summary>
public sealed class PhoneContactHandler(
    OshpazimDbContext db,
    CustomerProfileMerger merger,
    TimeProvider time,
    ILoggerFactory loggerFactory)
{
    private readonly ILogger _logger = loggerFactory.CreateLogger(BotWebhookEndpoints.LoggerCategory);

    public async Task HandleAsync(WebhookBot bot, Message message, CancellationToken cancellationToken)
    {
        var contact = message.Contact
            ?? throw new ArgumentException("The message carries no contact.", nameof(message));

        if (message.Chat.Type != ChatType.Private)
        {
            Ignore(bot, userId: null, "not a private chat");
            return;
        }

        if (message.From is not { IsBot: false } from || message.Chat.Id != from.Id)
        {
            Ignore(bot, userId: null, "not sent by the user of this private chat");
            return;
        }

        // A forwarded message keeps the original contact, user_id included: a number someone shared long ago
        // may belong to another person now. Only a contact the user sends right now counts.
        if (message.ForwardOrigin is not null)
        {
            Ignore(bot, userId: null, "forwarded");
            return;
        }

        if (message.ViaBot is not null)
        {
            Ignore(bot, userId: null, "sent via an inline bot");
            return;
        }

        if (contact.UserId is not long contactUserId || contactUserId != from.Id)
        {
            Ignore(bot, userId: null, "not the sender's own contact");
            return;
        }

        // users has no cook_id; the webhook has no tenant and looks the sender up across cooks.
        var userId = await db.Users
            .IgnoreQueryFilters([TenantFilter.Name])
            .Where(user => user.TelegramUserId == from.Id && user.DeletedAt == null)
            .Select(user => (long?)user.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (userId is not long id)
        {
            Ignore(bot, userId: null, "unknown Telegram user");
            return;
        }

        var now = time.GetUtcNow();
        var pending = await db.PhoneVerificationRequests.AnyAsync(
            request => request.UserId == id && request.BotId == bot.BotId
                && request.VerifiedAt == null && request.ExpiresAt > now,
            cancellationToken);
        if (!pending)
        {
            Ignore(bot, id, "no pending verification");
            return;
        }

        // Telegram's phone_number is always international: never read nine digits as a local Uzbek number.
        if (!PhoneNumber.TryNormalizeInternational(contact.PhoneNumber, out var phone))
        {
            Ignore(bot, id, "not a valid phone number");
            return;
        }

        // Merge first, then mark: the merge is idempotent, so Telegram redelivering after a failure is safe.
        var merge = await merger.MergeAsync(id, phone, cancellationToken);

        var verifiedAt = time.GetUtcNow();
        await db.PhoneVerificationRequests
            .Where(request => request.UserId == id && request.BotId == bot.BotId && request.VerifiedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(request => request.VerifiedAt, verifiedAt), cancellationToken);

        _logger.LogInformation(
            "Bot webhook contact for bot {BotId} verified the phone of user {UserId}: {Merged} profiles merged.",
            bot.BotId,
            id,
            merge.Merged);
    }

    private void Ignore(WebhookBot bot, long? userId, string reason) =>
        _logger.LogInformation(
            "Bot webhook contact for bot {BotId} (user {UserId}) ignored: {Reason}.", bot.BotId, userId, reason);
}
