namespace Oshpazim.Domain.Platform;

/// <summary>
/// An audited action: admin actions and every money change, with before/after values as raw JSON (jsonb).
/// Owner, support and cook actions name the acting user; courier actions name the courier link.
/// </summary>
public sealed class AuditLogEntry
{
    public long Id { get; set; }

    public AuditActorType ActorType { get; set; }

    /// <summary>The acting user (owner, support or cook); null for courier and system actions.</summary>
    public long? ActorUserId { get; set; }

    /// <summary>The courier link a courier action came through.</summary>
    public long? CourierLinkId { get; set; }

    /// <summary>The cook whose data changed; null for platform-only actions.</summary>
    public long? CookId { get; set; }

    public long? ImpersonatingCookId { get; set; }

    public required string Action { get; set; }

    public string? Entity { get; set; }

    public string? EntityId { get; set; }

    public string? Before { get; set; }

    public string? After { get; set; }

    public string? Reason { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
