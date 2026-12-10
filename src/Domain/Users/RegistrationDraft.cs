namespace Oshpazim.Domain.Users;

/// <summary>
/// A cook registration in progress in the platform bot (table <c>cook_registrations</c>): name, phone (the sender's
/// own contact), district, then a photo, which creates the cook. One per user.
/// </summary>
public sealed class RegistrationDraft
{
    public long Id { get; set; }

    public long UserId { get; set; }

    public RegistrationStep Step { get; set; }

    /// <summary>Where the cook came from (<c>src_</c>), or <c>invite</c>.</summary>
    public string? Source { get; set; }

    /// <summary>The <c>c_</c> invite, used up when the cook is created.</summary>
    public string? InviteToken { get; set; }

    /// <summary>
    /// The handover invite (<c>h_</c>) being taken, with <see cref="RegistrationStep.HandoverPhone"/>. Not a foreign
    /// key: a revoked invite is deleted, and the acceptance's conditional update decides then.
    /// </summary>
    public long? HandoverInviteId { get; set; }

    public string? DisplayName { get; set; }

    /// <summary>E.164, from a contact Telegram vouches for (<c>contact.user_id == from.id</c>).</summary>
    public string? Phone { get; set; }

    public string? District { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
