namespace Oshpazim.Domain.Platform;

/// <summary>One-time invite link for a cook or an admin.</summary>
public sealed class Invite
{
    public long Id { get; set; }

    public InviteType Type { get; set; }

    public required string Token { get; set; }

    /// <summary>User id of the creator.</summary>
    public long CreatedBy { get; set; }

    /// <summary>User id of the person who used the invite.</summary>
    public long? UsedBy { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? UsedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
