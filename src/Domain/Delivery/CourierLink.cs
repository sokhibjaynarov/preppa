namespace Oshpazim.Domain.Delivery;

/// <summary>A one-off delivery-list link for a courier, valid for one menu.</summary>
public sealed class CourierLink : ICookOwned
{
    public long Id { get; set; }

    public long CookId { get; set; }

    public long MenuId { get; set; }

    public string? CourierName { get; set; }

    /// <summary>Addresses on this link; null means all of the menu's addresses.</summary>
    public long[]? AddressIds { get; set; }

    /// <summary>The link's secret; null once revoked. The row stays: it records who collected cash.</summary>
    public string? Token { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>When CleanupExpiredLinks revoked the token.</summary>
    public DateTimeOffset? RevokedAt { get; set; }

    public DateTimeOffset? StartedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
