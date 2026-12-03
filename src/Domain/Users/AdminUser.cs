namespace Oshpazim.Domain.Users;

/// <summary>A user who can sign in to the admin panel.</summary>
public sealed class AdminUser
{
    public long Id { get; set; }

    public long UserId { get; set; }

    public User User { get; set; } = null!;

    public AdminRole Role { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
