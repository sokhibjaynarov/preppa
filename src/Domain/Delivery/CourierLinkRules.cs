using System.Buffers.Text;
using System.Security.Cryptography;
using Oshpazim.Domain.Orders;

namespace Oshpazim.Domain.Delivery;

/// <summary>Where a courier link stands at a given instant.</summary>
public enum CourierLinkState
{
    Active,

    /// <summary>Its 24 hours are over (CleanupExpiredLinks may also have cleared the token since).</summary>
    Expired,

    /// <summary>The cook revoked it before it expired.</summary>
    Revoked,
}

/// <summary>
/// The courier link rules (SPEC "Kuryer", "Rollar, kirish va xavfsizlik"; step 13): a random 32-character token for one
/// menu and the chosen addresses, valid for 24 hours; the courier moves orders on (preparing → on the way → delivered)
/// and enters the cash taken, at most what is still owed on the order (no customer credit).
/// </summary>
public static class CourierLinkRules
{
    public const int TokenLength = 32;

    public const int MaxNameLength = 60;

    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    /// <summary>24 random bytes as base64url: 32 characters, 192 bits.</summary>
    public static string NewToken() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(24));

    /// <summary>A cheap shape check before any database lookup.</summary>
    public static bool LooksLikeToken(string? token) =>
        token is { Length: TokenLength } && token.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    public static CourierLinkState State(CourierLink link, DateTimeOffset now)
    {
        if (link.ExpiresAt <= now)
        {
            return CourierLinkState.Expired;
        }

        return link.Token is null || link.RevokedAt is not null ? CourierLinkState.Revoked : CourierLinkState.Active;
    }

    /// <summary>Null address ids mean every address of the menu.</summary>
    public static bool CoversAddress(CourierLink link, long addressId) => link.AddressIds is null || link.AddressIds.Contains(addressId);

    /// <summary>Two links share an address (null = all, which overlaps anything).</summary>
    public static bool Overlaps(IReadOnlyCollection<long>? first, IReadOnlyCollection<long>? second) =>
        first is null || second is null || first.Intersect(second).Any();

    /// <summary>"Yo'lga chiqdim": only orders being prepared go on the way.</summary>
    public static bool CanDepart(OrderStatus status) => status == OrderStatus.Preparing;

    /// <summary>"Yetkazildi": straight from preparing too (the courier may skip "Yo'lga chiqdim").</summary>
    public static bool CanDeliver(OrderStatus status) => status is OrderStatus.Preparing or OrderStatus.OnTheWay;

    /// <summary>Cash the courier took: above zero and at most what is still owed on the order.</summary>
    public static bool CashWithinRemaining(long remaining, long amount) => amount > 0 && amount <= remaining;

    public static bool ValidName(string? name) => string.IsNullOrWhiteSpace(name) || name.Trim().Length <= MaxNameLength;
}
