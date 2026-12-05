namespace Oshpazim.Domain.Platform;

/// <summary>Message from the platform to cooks. <see cref="Audience"/> is raw JSON (jsonb).</summary>
public sealed class Broadcast
{
    public long Id { get; set; }

    public required string Text { get; set; }

    public required string Audience { get; set; }

    public int SentCount { get; set; }

    public int FailedCount { get; set; }

    /// <summary>Admin user id of the sender; null once that admin was removed (the broadcast stays).</summary>
    public long? CreatedBy { get; set; }

    public BroadcastStatus Status { get; set; }

    /// <summary>When the text was last sent as a test to the sender.</summary>
    public DateTimeOffset? TestedAt { get; set; }

    /// <summary>Hash of the text that was tested; a changed text must be tested again.</summary>
    public string? TestedTextHash { get; set; }

    public DateTimeOffset? StartedAt { get; set; }

    public int RecipientCount { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
