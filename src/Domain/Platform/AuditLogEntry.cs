namespace Oshpazim.Domain.Platform;

/// <summary>An admin action, with before/after values as raw JSON (jsonb).</summary>
public sealed class AuditLogEntry
{
    public long Id { get; set; }

    public long AdminUserId { get; set; }

    public long? ImpersonatingCookId { get; set; }

    public required string Action { get; set; }

    public string? Entity { get; set; }

    public string? EntityId { get; set; }

    public string? Before { get; set; }

    public string? After { get; set; }

    public string? Reason { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
