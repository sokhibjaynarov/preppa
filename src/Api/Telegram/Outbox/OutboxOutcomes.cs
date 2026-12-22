using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Owner;
using Preppa.Api.Telegram.Platform;
using Preppa.Domain.Platform;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Api.Telegram.Outbox;

/// <summary>
/// Writes what became of a claimed message, in a short transaction of its own after the call: sent, given back, put off,
/// moved to the platform bot or given up. A message another sender has taken since (the lease ran out) is left to it.
/// </summary>
public sealed class OutboxOutcomes(
    PreppaDbContext db,
    CookMessenger messenger,
    PlatformAlerts alerts,
    AfterCommit afterCommit,
    OutboxSignal signal,
    TimeProvider time,
    ILogger<OutboxOutcomes> logger)
{
    /// <summary>
    /// How long a message is offered to a Telegram that does not take it (no answer, 5xx, 429), however many tries that
    /// is: an outage of hours loses nothing. Older than this it is given up at its next failure and the owners hear of it.
    /// </summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(12);

    /// <summary>
    /// Tries through the cook's own bot before a cook message moves to the platform bot (about eight minutes): the cook
    /// should not wait for a bot that may be down for hours when another one can bring the message.
    /// </summary>
    public const int AttemptsBeforeFallback = 10;

    /// <summary>The owners hear at most this often that messages are being given up.</summary>
    public static readonly TimeSpan ExpiredAlertInterval = TimeSpan.FromHours(6);

    private static readonly TimeSpan FirstRetry = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan MaxRetry = TimeSpan.FromMinutes(5);

    /// <summary>Telegram took it (whoever holds the row now: it must not go out again).</summary>
    public Task SentAsync(ClaimedMessage message, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        return db.OutboxMessages.Where(row => row.Id == message.Id && row.SentAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.SentAt, now), cancellationToken);
    }

    /// <summary>Not sent because the sender is stopping: due again at once, for the next one.</summary>
    public Task ReturnedAsync(ClaimedMessage message, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        return db.OutboxMessages
            .Where(row => row.Id == message.Id && row.SentAt == null && row.FailedAt == null && row.NextAttemptAt == message.LeaseUntil)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.NextAttemptAt, now), cancellationToken);
    }

    /// <summary><see cref="OutboxMessage.ExpiresAt"/> passed: a reminder nobody needs any more. No owner alert.</summary>
    public async Task ExpiredAsync(ClaimedMessage message, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (await LockAsync(message, cancellationToken) is { } row)
        {
            row.FailedAt = time.GetUtcNow();
            row.LastError = row.LastError is null ? "expired" : $"expired; {row.LastError}";
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
    }

    public async Task FailedAsync(ClaimedMessage message, OutboxFailure failure, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (await LockAsync(message, cancellationToken) is not { } row)
        {
            return;
        }

        // The cook's own bot cannot bring it, or kept failing for too long (5xx, no answer, 429): a cook message still
        // goes out, from the platform bot (SPEC "Oshpazga xabarlar qaysi botdan").
        if (row.FallbackBotId is not null
            && (failure.NoChat || failure.IsBotBroken || (!failure.IsFinal && row.Attempts + 1 >= AttemptsBeforeFallback)))
        {
            await MoveToFallbackAsync(row, message.CookId, failure, cancellationToken);
        }
        else
        {
            await PutOffOrGiveUpAsync(row, message.CookId, failure, cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        afterCommit.Run();
    }

    /// <summary>The row while this sender still holds it, else null.</summary>
    private async Task<OutboxMessage?> LockAsync(ClaimedMessage message, CancellationToken cancellationToken)
    {
        // outbox_messages has no cook_id: a platform table, no tenant clause to add.
        var row = await db.OutboxMessages
            .FromSql($"SELECT * FROM outbox_messages WHERE id = {message.Id} AND sent_at IS NULL AND failed_at IS NULL FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);
        return row?.NextAttemptAt == message.LeaseUntil ? row : null;
    }

    private async Task PutOffOrGiveUpAsync(OutboxMessage row, long? cookId, OutboxFailure failure, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        row.Attempts++;
        row.LastError = failure.Error;

        // A private chat (positive id) refused with 403: the customer blocked the cook's bot.
        if (failure.ErrorCode == 403 && row.ChatId > 0 && cookId is long refusingCookId)
        {
            await CustomerMessaging.SetAsync(db, refusingCookId, row.ChatId, canMessage: false, cancellationToken);
        }

        var isTooOld = now - row.CreatedAt >= MaxAge;
        if (!failure.IsFinal && !isTooOld)
        {
            // After a 429 never before Telegram allows it.
            var delay = RetryDelay(row.Attempts);
            row.NextAttemptAt = now + (failure.RetryAfter > delay ? failure.RetryAfter.Value : delay);
            return;
        }

        row.FailedAt = now;
        logger.LogWarning(
            "Outbox message {MessageId} ({Method}) of bot {BotId} to chat {ChatId} failed for good after {Attempts} attempts.",
            row.Id, row.Method, row.BotId, row.ChatId, row.Attempts);
        await AlertOwnersAsync(row, cancellationToken);
        if (!failure.IsFinal && await AlertThrottles.TryTakeAsync(db, "outbox:expired", now, ExpiredAlertInterval, cancellationToken))
        {
            await alerts.NotifyOwnersAsync(
                "owner.outbox_expired",
                null,
                cancellationToken,
                ("hours", ((int)MaxAge.TotalHours).ToString(CultureInfo.InvariantCulture)),
                ("error", failure.Error));
        }
    }

    /// <summary>
    /// A cook message the cook's own bot refused (403: the cook has not pressed Start, or blocked it; 400 "chat not
    /// found": never opened it; 401: its token is broken; or the bot is unknown), or could not bring in
    /// <see cref="AttemptsBeforeFallback"/> tries, moves, as the same row, to its fallback (the platform bot) and is due at
    /// once: it is sent once and no owner alert is queued, its failure alert still holds for the platform attempt. A 403 or
    /// 400 turns <c>cook_chat_access</c> off, so later messages go to the platform bot directly; the daily hint follows. SPEC
    /// "Oshpazga xabarlar qaysi botdan".
    /// </summary>
    private async Task MoveToFallbackAsync(OutboxMessage row, long? cookId, OutboxFailure failure, CancellationToken cancellationToken)
    {
        var refusedBy = row.BotId;
        var fallbackBotId = row.FallbackBotId!.Value;
        var chatId = row.ChatId;
        var now = time.GetUtcNow();
        row.LastError = $"{failure.Error}; moved to the platform bot";
        row.BotId = fallbackBotId;
        row.FallbackBotId = null;
        row.Attempts = 0;
        row.NextAttemptAt = now;

        // The rest of this chat's line on the cook's bot (earlier parts of one summary, later messages) moves with it,
        // in the same transaction: left behind, they would be sent after what was queued for the platform bot in the
        // meantime (access is off now), or after the hint. Rows without a fallback (the cook's command menu, replies
        // to the cook as a customer) stay: the platform bot cannot carry them.
        await db.OutboxMessages
            .Where(other => other.BotId == refusedBy && other.ChatId == chatId && other.FallbackBotId != null
                && other.SentAt == null && other.FailedAt == null && other.Id != row.Id)
            .ExecuteUpdateAsync(set => set
                .SetProperty(other => other.BotId, fallbackBotId)
                .SetProperty(other => other.FallbackBotId, (long?)null)
                .SetProperty(other => other.Attempts, 0)
                .SetProperty(other => other.NextAttemptAt, now), cancellationToken);
        afterCommit.Add(signal.Notify);

        if (cookId is not long refusingCookId)
        {
            return;
        }

        // Only a refusal says that the cook may not be written to; a bot that failed for a while says nothing about it.
        if (failure.NoChat)
        {
            await db.CookBots.IgnoreQueryFilters([TenantFilter.Name])
                .Where(bot => bot.BotId == refusedBy && bot.CookChatAccess)
                .ExecuteUpdateAsync(set => set.SetProperty(bot => bot.CookChatAccess, false).SetProperty(bot => bot.CookChatAccessAt, now), cancellationToken);
        }

        logger.LogInformation(
            "Outbox message {MessageId} of bot {BotId} not taken ({ErrorCode}): moved to the platform bot.",
            row.Id, refusedBy, failure.ErrorCode);
        if (await messenger.ChatAsync(refusingCookId, cancellationToken) is { } chat && chat.TelegramUserId == chatId)
        {
            await messenger.HintAsync(chat, failure.NoChat ? CookHint.Start : CookHint.Broken, cancellationToken);
        }
    }

    /// <summary>
    /// A message that carries an <see cref="OutboxFailureAlert"/> (the deadline summary) failed for good: the owners hear
    /// about its event once, in the same transaction that marks it failed; a later failing message of the same event
    /// adds nothing. Two failing at the very same moment collide on the unique <c>(alert_key, chat_id)</c>: the loser
    /// rolls back and writes again, when the alert is already there. The alert itself carries none, so this never loops.
    /// </summary>
    private async Task AlertOwnersAsync(OutboxMessage row, CancellationToken cancellationToken)
    {
        if (OutboxFailureAlert.Read(row.FailureAlert) is not { } alert)
        {
            return;
        }

        var values = alert.Values.Select(pair => (pair.Key, pair.Value)).Append(("error", row.LastError ?? "")).ToArray();
        await alerts.NotifyOwnersOnceAsync(alert.Event, alert.Key, cancellationToken, values);
    }

    /// <summary>1 s, 2 s, 4 s … up to 5 minutes.</summary>
    private static TimeSpan RetryDelay(int attempts) =>
        TimeSpan.FromTicks(Math.Min(FirstRetry.Ticks << Math.Min(attempts - 1, 20), MaxRetry.Ticks));
}
