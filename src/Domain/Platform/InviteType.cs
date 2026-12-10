namespace Oshpazim.Domain.Platform;

public enum InviteType
{
    Cook,
    Admin,

    /// <summary>Hands an admin-made (ownerless) cook to its owner: <c>h_&lt;token&gt;</c>, always with <see cref="Invite.CookId"/>.</summary>
    CookHandover,
}
