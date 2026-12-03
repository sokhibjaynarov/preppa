namespace Oshpazim.Domain.Platform;

/// <summary>Message from the platform to cooks. <see cref="Audience"/> is raw JSON (jsonb).</summary>
public sealed class Broadcast
{
    public long Id { get; set; }

    public required string Text { get; set; }

    public required string Audience { get; set; }

    public int SentCount { get; set; }

    public int FailedCount { get; set; }

    /// <summary>Admin user id of the sender.</summary>
    public long CreatedBy { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
