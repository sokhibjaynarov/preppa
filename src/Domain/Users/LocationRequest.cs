namespace Oshpazim.Domain.Users;

/// <summary>
/// A pending "send your location through the bot" request (SPEC "Manzillar va xarita" → "Zaxira yo'l"), the same scheme
/// as <see cref="PhoneVerificationRequest"/>: the Mini App asks, the cook's bot sends a <c>request_location</c> button,
/// and the webhook records the point only from this user's private chat with this bot while the request is fresh.
/// A platform table (no tenant): one row per (user, bot); a new request replaces the old one.
/// </summary>
public sealed class LocationRequest
{
    /// <summary>How long a request waits for the location message.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    public long Id { get; set; }

    /// <summary>The Telegram user who asked. No navigation: users carry the tenant filter.</summary>
    public long UserId { get; set; }

    /// <summary>Telegram bot id of the cook bot whose Mini App started the request.</summary>
    public long BotId { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public double? Lat { get; set; }

    public double? Lng { get; set; }

    /// <summary>When the location arrived; null while pending.</summary>
    public DateTimeOffset? ReceivedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
