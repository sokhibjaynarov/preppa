namespace Oshpazim.Domain.Platform;

/// <summary>A failed Telegram Bot API call. <see cref="CookId"/> is null for the platform bot.</summary>
public sealed class BotError
{
    public long Id { get; set; }

    public long? CookId { get; set; }

    /// <summary>Telegram bot id.</summary>
    public long BotId { get; set; }

    public long? ChatId { get; set; }

    public required string Method { get; set; }

    public int? ErrorCode { get; set; }

    public string? Description { get; set; }

    public DateTimeOffset? ResolvedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
