using Microsoft.EntityFrameworkCore;
using Preppa.Api.Telegram;
using Preppa.Api.Telegram.Outbox;
using Preppa.Domain.Cooks;
using Preppa.Infrastructure.Courier;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Api.Courier;

/// <summary>
/// Step 13 decision 10 (SPEC "Kuryer" 4–5): the customers whose orders the courier just moved hear it from the cook's
/// bot, one message per customer, in their own language, queued in the courier's transaction (so a press that moved
/// nothing, or failed, sends nothing). Only customers the bot may write to; no address or phone in the text.
/// </summary>
public sealed class CourierNotifications(PreppaDbContext db, BotTexts texts, BotOutbox outbox, TimeProvider time)
{
    /// <summary>"On the way" says nothing any more once the food must have come: it is not sent later than this.</summary>
    private static readonly TimeSpan OnTheWayLifetime = TimeSpan.FromHours(2);

    public const string OnTheWay = "bot.order_on_the_way";

    public const string Delivered = "bot.order_delivered";

    public async Task TellAsync(long cookId, IReadOnlyList<CourierOrderChange> changed, string key, CancellationToken cancellationToken)
    {
        var customerIds = changed.Select(change => change.CookCustomerId).Distinct().ToList();
        var bot = await db.CookBots.AsNoTracking().Where(row => row.Status == CookBotStatus.Active)
            .Select(row => (long?)row.BotId).FirstOrDefaultAsync(cancellationToken);
        if (customerIds.Count == 0 || bot is not long botId)
        {
            return;
        }

        var customers = await db.CookCustomers.AsNoTracking()
            .Where(profile => customerIds.Contains(profile.Id) && profile.CanMessage
                && profile.User.TelegramUserId != null && profile.User.DeletedAt == null)
            .OrderBy(profile => profile.Id)
            .Select(profile => new { TelegramUserId = profile.User.TelegramUserId!.Value, profile.User.Language })
            .ToListAsync(cancellationToken);
        if (customers.Count == 0)
        {
            return;
        }

        var cook = await db.Cooks.AsNoTracking().Select(row => row.DisplayName).SingleAsync(cancellationToken);
        DateTimeOffset? expiresAt = key == OnTheWay ? time.GetUtcNow() + OnTheWayLifetime : null;
        foreach (var customer in customers)
        {
            var text = await texts.GetAsync(key, customer.Language, cookId, cancellationToken, ("cook", cook));
            outbox.Send(botId, customer.TelegramUserId, text, expiresAt: expiresAt);
        }
    }
}
