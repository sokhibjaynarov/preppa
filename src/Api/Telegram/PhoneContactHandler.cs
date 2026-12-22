using Microsoft.EntityFrameworkCore;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Users;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace Preppa.Api.Telegram;

/// <summary>
/// Phone verification (SPEC "Mijoz profillari"): a contact message in the bot's private chat whose
/// <c>contact.user_id</c> equals <c>from.id</c> is the sender's own number, delivered by Telegram. It counts only
/// while the sender has a pending request started from this bot's Mini App (<c>POST /api/customer/phone</c>).
/// </summary>
public sealed class PhoneContactHandler(
    PreppaDbContext db,
    CustomerProfileMerger merger,
    TimeProvider time,
    ILoggerFactory loggerFactory)
{
    private readonly ILogger _logger = loggerFactory.CreateLogger(BotWebhookEndpoints.LoggerCategory);

    public async Task HandleAsync(WebhookBot bot, Message message, CancellationToken cancellationToken)
    {
        if (OwnContact.Check(message, out var phone) is { } reason)
        {
            Ignore(bot, userId: null, reason);
            return;
        }

        var from = message.From!;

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

        // Merge first, then mark: the merge is idempotent, so Telegram redelivering after a failure is safe.
        if (await merger.MergeAsync(id, phone, bot.CookId, cancellationToken) is not { } merge)
        {
            Ignore(bot, id, "the person's data was erased meanwhile");
            return;
        }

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
