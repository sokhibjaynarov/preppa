namespace Preppa.Domain.Platform;

/// <summary>
/// A Bot API call a webhook handler or a job decided to make (table <c>outbox_messages</c>). It is written in the same
/// transaction as the change it belongs to and sent afterwards by the outbox sender, which retries failures. Sent at
/// least once: a crash between the call and marking it sent repeats it.
/// </summary>
public sealed class OutboxMessage
{
    public long Id { get; set; }

    /// <summary>Telegram bot id the call is made as (platform bot or cook bot).</summary>
    public long BotId { get; set; }

    public long ChatId { get; set; }

    /// <summary>Bot API method: <c>sendMessage</c> or <c>leaveChat</c>.</summary>
    public required string Method { get; set; }

    /// <summary>The call's parameters (jsonb). A message text is personal data: never logged.</summary>
    public string? Payload { get; set; }

    public int Attempts { get; set; }

    /// <summary>
    /// When it is due. While the sender calls Telegram it is the end of the sender's lease: the row is still pending, so
    /// it keeps its place at the head of its chat's line, but nobody else picks it up; a sender that died with it is
    /// followed by another one once the lease ends.
    /// </summary>
    public DateTimeOffset NextAttemptAt { get; set; }

    /// <summary>
    /// A message that is worthless later (a reminder of a deadline): not sent after this moment. Null: it goes out
    /// whenever Telegram takes it.
    /// </summary>
    public DateTimeOffset? ExpiresAt { get; set; }

    public DateTimeOffset? SentAt { get; set; }

    /// <summary>
    /// Set when it will never be sent: Telegram refused the call for good (4xx other than 429), Telegram did not take it
    /// within the sender's age limit, or <see cref="ExpiresAt"/> passed.
    /// </summary>
    public DateTimeOffset? FailedAt { get; set; }

    /// <summary>Telegram's error code and description of the last failure; never a token.</summary>
    public string? LastError { get; set; }

    /// <summary>
    /// Raw JSON (jsonb) <c>{"key": …, "values": {…}}</c>: the owner alert to queue if this message fails for good
    /// (e.g. "Deadline xulosasi yuborilmadi"). Null: no alert.
    /// </summary>
    public string? FailureAlert { get; set; }

    /// <summary>
    /// On an owner alert queued because another message failed for good: the event it reports (e.g.
    /// <c>summary:&lt;menuId&gt;</c>). Unique per chat, so one event alerts each owner once, however many of its
    /// messages fail.
    /// </summary>
    public string? AlertKey { get; set; }

    /// <summary>
    /// On a message to a cook through the cook's own bot: the platform bot it moves to if that bot refuses it (403 or
    /// 400 "chat not found": the cook has not pressed Start or blocked it; 401: the token is broken; or its attempts ran out). Null after the move, and on every other row.
    /// </summary>
    public long? FallbackBotId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
