namespace Oshpazim.Domain.Delivery;

/// <summary>How a cook prices delivery (19-qadam "Yetkazish shartlari"); the same for every address.</summary>
public enum DeliveryMode
{
    /// <summary>Delivery is always free.</summary>
    Free,

    /// <summary>One fee for every order (<see cref="DeliveryTerms.FixedFee"/>).</summary>
    Fixed,

    /// <summary><see cref="DeliveryTerms.BaseFee"/> + <see cref="DeliveryTerms.PerKmFee"/> × straight-line km from the kitchen.</summary>
    Distance,

    /// <summary>The cook calls a taxi and the customer pays the driver: nothing is added to the order.</summary>
    Taxi,
}

/// <summary>
/// One cook's delivery terms (1:1 with the cook; a missing row means "fixed 0, not configured"). Amounts are whole so'm.
/// The kitchen point is private: it never leaves the server, the customer only sees the distance to it.
/// </summary>
public sealed class DeliveryTerms : ICookOwned
{
    public long Id { get; set; }

    public long CookId { get; set; }

    public DeliveryMode Mode { get; set; } = DeliveryMode.Fixed;

    public long FixedFee { get; set; }

    public long BaseFee { get; set; }

    public long PerKmFee { get; set; }

    /// <summary>Farthest delivery in <see cref="DeliveryMode.Distance"/> mode (0.5–100 km); null = no limit.</summary>
    public decimal? MaxRadiusKm { get; set; }

    public double? KitchenLat { get; set; }

    public double? KitchenLng { get; set; }

    /// <summary>Free delivery from this food subtotal.</summary>
    public long? FreeFromSubtotal { get; set; }

    /// <summary>Free delivery from this many portions (sum of line quantities; a set is one).</summary>
    public int? FreeFromPortions { get; set; }

    /// <summary>Free delivery within this many km of the kitchen.</summary>
    public decimal? FreeWithinKm { get; set; }

    /// <summary>Customers may pick the order up themselves (free, no address).</summary>
    public bool PickupEnabled { get; set; }

    /// <summary>Where to pick it up: public, shown to every customer of the cook.</summary>
    public string? PickupText { get; set; }

    public string? PickupLandmark { get; set; }

    public string? PickupNote { get; set; }

    public double? PickupLat { get; set; }

    public double? PickupLng { get; set; }

    /// <summary>When the cook first saved the terms on purpose (the start checklist step); null until then.</summary>
    public DateTimeOffset? ConfiguredAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>The terms of a cook without a row: fixed 0, not configured.</summary>
    public static DeliveryTerms Default(long cookId) => new() { CookId = cookId, Mode = DeliveryMode.Fixed };
}
