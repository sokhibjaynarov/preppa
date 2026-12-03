namespace Oshpazim.Domain.Platform;

/// <summary>
/// A Telegram update a bot webhook accepted (table <c>telegram_updates</c>). The (bot id, update id) key makes each
/// update run once. Only the kind is kept, never the body: updates carry names and phones. Kept 7 days.
/// </summary>
public sealed class ReceivedUpdate
{
    /// <summary>Telegram bot id (platform bot or cook bot).</summary>
    public long BotId { get; set; }

    public long UpdateId { get; set; }

    /// <summary>The update kind, e.g. <c>message</c>, <c>my_chat_member</c>, <c>managed_bot</c>.</summary>
    public required string Kind { get; set; }

    /// <summary>When the webhook accepted the update.</summary>
    public DateTimeOffset CreatedAt { get; set; }
}
