using Oshpazim.Domain.Cooks;

namespace Oshpazim.Domain.Users;

/// <summary>Any Telegram user: customer, cook owner or admin.</summary>
public sealed class User
{
    public long Id { get; set; }

    public long TelegramUserId { get; set; }

    public required string FirstName { get; set; }

    public string? Username { get; set; }

    public string? Phone { get; set; }

    public Language Language { get; set; } = Language.Uz;

    public DateTimeOffset? DeletedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>This user's customer profiles, one per cook.</summary>
    public ICollection<CookCustomer> CustomerProfiles { get; set; } = [];

    /// <summary>Cooks this user owns.</summary>
    public ICollection<Cook> OwnedCooks { get; set; } = [];
}
