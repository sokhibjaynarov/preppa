using Oshpazim.Domain.Users;

namespace Oshpazim.Domain.Platform;

/// <summary>
/// An admin acting as a cook ("Oshpazning ko'zi bilan"). Platform table: not cook-owned, so no tenant filter.
/// The one-time code (stored only as a hash) is exchanged for the cook's token while it is unused and unexpired.
/// </summary>
public sealed class ImpersonationSession
{
    public long Id { get; set; }

    /// <summary>The admin user (admin_users.id) who acts.</summary>
    public long AdminUserId { get; set; }

    public long CookId { get; set; }

    /// <summary>The admin's role when the session started. Any change of the admin's role after that ends it, also before the exchange.</summary>
    public AdminRole AdminRole { get; set; }

    public required string Reason { get; set; }

    public bool CanWrite { get; set; }

    public required string CodeHash { get; set; }

    public DateTimeOffset CodeExpiresAt { get; set; }

    public DateTimeOffset? CodeUsedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? EndedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
