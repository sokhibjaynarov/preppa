namespace Oshpazim.Domain.Users;

/// <summary>A user who can sign in to the admin panel.</summary>
public sealed class AdminUser
{
    public long Id { get; set; }

    /// <summary>
    /// The admin's user. Deliberately no navigation: users carry the tenant query filter and admin_users does not,
    /// so a navigation could silently resolve to nothing in a cook-scoped context. Join on the id instead.
    /// </summary>
    public long UserId { get; set; }

    public AdminRole Role { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
