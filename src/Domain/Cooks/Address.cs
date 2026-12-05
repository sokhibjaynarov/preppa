namespace Oshpazim.Domain.Cooks;

/// <summary>
/// A delivery address (SPEC "Manzillar va xarita"): a shared one the cook creates (an office, a building; linked to
/// groups, the only kind with threshold bonuses, its own contact and fee) or a customer's personal one (home, work;
/// fee from <see cref="Cook.DefaultDeliveryFee"/>). Never deleted: <see cref="Active"/> turns false. Fees are whole so'm.
/// A personal address is private: only its customer, the cook and that day's courier see it; never support or the owner.
/// </summary>
public sealed class Address : ICookOwned
{
    public const int MaxName = 100;

    public const int MaxText = 300;

    public const int MaxField = 100;

    public long Id { get; set; }

    public long CookId { get; set; }

    public AddressKind Kind { get; set; }

    /// <summary>The owner of a personal address; null on a shared one.</summary>
    public long? CookCustomerId { get; set; }

    /// <summary>A shared address's name, or the customer's label of a personal one ("Uy", "Ish").</summary>
    public required string Name { get; set; }

    /// <summary>Null only on a personal address the cook entered for a phone customer; then <see cref="AddressText"/> is set.</summary>
    public double? Lat { get; set; }

    public double? Lng { get; set; }

    public string? AddressText { get; set; }

    /// <summary>Entrance (podyezd).</summary>
    public string? Entrance { get; set; }

    public string? Floor { get; set; }

    /// <summary>Flat or room.</summary>
    public string? Apartment { get; set; }

    /// <summary>A landmark (mo'ljal).</summary>
    public string? Landmark { get; set; }

    public string? Note { get; set; }

    /// <summary>Shared only: the contact person at the address.</summary>
    public string? ContactName { get; set; }

    public string? ContactPhone { get; set; }

    /// <summary>Shared only (set there, null on personal).</summary>
    public long? DeliveryFee { get; set; }

    public bool Active { get; set; } = true;

    /// <summary>The creating request's id: a repeated "save" returns the first address instead of a second one.</summary>
    public Guid? ClientRequestId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public bool HasPoint => Lat is not null && Lng is not null;
}
