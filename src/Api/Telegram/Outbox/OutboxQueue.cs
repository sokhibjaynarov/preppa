using Microsoft.EntityFrameworkCore;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Api.Telegram.Outbox;

/// <summary>A pending message the sender holds until <see cref="LeaseUntil"/>.</summary>
public sealed class ClaimedMessage
{
    public long Id { get; set; }

    public long BotId { get; set; }

    public long ChatId { get; set; }

    public string Method { get; set; } = "";

    public string? Payload { get; set; }

    /// <summary>The row's <c>next_attempt_at</c> as this claim wrote it: another value means another sender has it now.</summary>
    public DateTimeOffset LeaseUntil { get; set; }

    public DateTimeOffset? ExpiresAt { get; set; }

    /// <summary>The bot's cook; null for the platform bot and for a bot that is gone.</summary>
    public long? CookId { get; set; }
}

/// <param name="Pending">Messages not sent yet.</param>
/// <param name="OldestPendingAt">When the oldest of them was written; null when none waits.</param>
/// <param name="FailedLastDay">Messages given up in the last 24 hours.</param>
public sealed record OutboxState(int Pending, DateTimeOffset? OldestPendingAt, int FailedLastDay);

/// <summary>
/// Reads and claims <c>outbox_messages</c> (a platform table: no <c>cook_id</c>, so no tenant clause). A chat's line is
/// its pending rows in id order, and only the first of them may go: while a message is being sent its row stays pending
/// with <c>next_attempt_at</c> at the end of the sender's lease, so it keeps the rest of its line waiting and nobody else
/// takes it. No row lock and no transaction outlives the claim.
/// </summary>
public static class OutboxQueue
{
    /// <summary>
    /// Takes up to <paramref name="limit"/> due messages for <paramref name="lease"/>, at most <paramref name="perBot"/>
    /// per bot counting the calls it already has in flight. The bots with the fewest calls in flight go first, then the
    /// oldest message, so one bot's long queue never holds up another bot. One pass over the pending rows (the partial
    /// index <c>ix_outbox_messages_pending</c>), whatever their number: MATERIALIZED, or a planner that expects one due row
    /// works <c>ranked</c> out again for each of them.
    /// </summary>
    public static Task<List<ClaimedMessage>> ClaimAsync(
        PreppaDbContext db,
        DateTimeOffset now,
        TimeSpan lease,
        int limit,
        int perBot,
        IReadOnlyDictionary<long, int> inFlight,
        CancellationToken cancellationToken)
    {
        var until = now + lease;
        var bots = inFlight.Keys.ToArray();
        var calls = bots.Select(bot => inFlight[bot]).ToArray();
        return db.Database.SqlQuery<ClaimedMessage>(
                $"""
                WITH heads AS (
                    SELECT DISTINCT ON (bot_id, chat_id) id, bot_id, next_attempt_at
                    FROM outbox_messages
                    WHERE sent_at IS NULL AND failed_at IS NULL
                    ORDER BY bot_id, chat_id, id
                ), ranked AS MATERIALIZED (
                    SELECT heads.id,
                           coalesce(busy.calls, 0) + row_number() OVER (PARTITION BY heads.bot_id ORDER BY heads.id) AS place
                    FROM heads
                    LEFT JOIN unnest({bots}, {calls}) AS busy (bot_id, calls) ON busy.bot_id = heads.bot_id
                    WHERE heads.next_attempt_at <= {now}
                ), due AS (
                    SELECT message.id
                    FROM ranked
                    JOIN outbox_messages AS message ON message.id = ranked.id
                    WHERE ranked.place <= {perBot}
                      AND message.sent_at IS NULL AND message.failed_at IS NULL AND message.next_attempt_at <= {now}
                    ORDER BY ranked.place, ranked.id
                    LIMIT {limit}
                    FOR UPDATE OF message SKIP LOCKED
                )
                UPDATE outbox_messages AS message
                SET next_attempt_at = {until}
                FROM due
                WHERE message.id = due.id
                RETURNING message.id, message.bot_id, message.chat_id, message.method, message.payload::text AS payload,
                          message.next_attempt_at AS lease_until, message.expires_at,
                          (SELECT bot.cook_id FROM cook_bots AS bot WHERE bot.bot_id = message.bot_id) AS cook_id
                """)
            .ToListAsync(cancellationToken);
    }

    /// <summary>What the monitoring page shows of the queue.</summary>
    public static async Task<OutboxState> StateAsync(PreppaDbContext db, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var pending = db.OutboxMessages.Where(message => message.SentAt == null && message.FailedAt == null);
        var since = now - TimeSpan.FromHours(24);
        return new OutboxState(
            await pending.CountAsync(cancellationToken),
            await pending.MinAsync(message => (DateTimeOffset?)message.CreatedAt, cancellationToken),
            await db.OutboxMessages.CountAsync(message => message.FailedAt >= since, cancellationToken));
    }
}
