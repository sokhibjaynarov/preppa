namespace Oshpazim.Domain.Platform;

/// <summary>
/// The latest webhook health check of one bot (the platform bot or a cook's bot), written by WebhookHealthCheckJob.
/// <see cref="CookId"/> is null for the platform bot.
/// </summary>
public sealed class WebhookCheck
{
    /// <summary>Telegram bot id (primary key).</summary>
    public long BotId { get; set; }

    public long? CookId { get; set; }

    public DateTimeOffset CheckedAt { get; set; }

    public int PendingUpdateCount { get; set; }

    public DateTimeOffset? LastErrorAt { get; set; }

    public string? LastErrorMessage { get; set; }

    public bool UrlMatches { get; set; }

    public string? CheckError { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
