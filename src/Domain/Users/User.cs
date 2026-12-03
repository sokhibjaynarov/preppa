using Oshpazim.Domain.Cooks;

namespace Oshpazim.Domain.Users;

/// <summary>Any Telegram user: customer, cook owner or admin.</summary>
public sealed class User
{
    public long Id { get; set; }

    /// <summary>
    /// Null for a phone customer a cook added by name and phone. Such a user is visible only to that cook
    /// and gets no bot messages until they open the Mini App and their profiles are merged.
    /// </summary>
    public long? TelegramUserId { get; set; }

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
