namespace Oshpazim.Domain.Users;

/// <summary>
/// A customer asked, in a cook's Mini App, to confirm their phone. The phone counts as verified only when the
/// user's own contact then reaches that cook bot's webhook before <see cref="ExpiresAt"/>. A platform table:
/// no cook_id, no tenant filter; only the Mini App endpoint and the bot webhook touch it.
/// </summary>
public sealed class PhoneVerificationRequest
{
    /// <summary>How long a pending request waits for the contact message.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    public long Id { get; set; }

    /// <summary>The Telegram user who asked. No navigation: users carry the tenant filter (see <see cref="AdminUser"/>).</summary>
    public long UserId { get; set; }

    /// <summary>Telegram bot id of the cook bot whose Mini App started the request.</summary>
    public long BotId { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>When the contact arrived and the profiles were merged; null while pending.</summary>
    public DateTimeOffset? VerifiedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
