namespace Oshpazim.Domain.Platform;

/// <summary>One-time invite link for a cook, an admin, or the handover of an ownerless cook.</summary>
public sealed class Invite
{
    public long Id { get; set; }

    public InviteType Type { get; set; }

    public required string Token { get; set; }

    /// <summary>User id of the creator.</summary>
    public long CreatedBy { get; set; }

    /// <summary>User id of the person who used the invite.</summary>
    public long? UsedBy { get; set; }

    /// <summary>The cook a <see cref="InviteType.CookHandover"/> link hands over; null for the other types (DB check).</summary>
    public long? CookId { get; set; }

    /// <summary>
    /// The handover's optional "Oshpaz telefoni" (E.164): only the person whose own contact has this number may take
    /// the cook. Null: whoever opens the link first.
    /// </summary>
    public string? ExpectedPhone { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? UsedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
