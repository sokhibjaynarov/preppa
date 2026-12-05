namespace Oshpazim.Domain.Cooks;

/// <summary>Who saves an address: the customer in the Mini App, or the cook in the panel.</summary>
public enum AddressAuthor
{
    Customer,
    Cook,
}

public enum AddressProblem
{
    /// <summary>No map point where one is required (every address but a cook-entered personal one).</summary>
    PointRequired,

    /// <summary>Only one of lat/lng, or outside the valid range.</summary>
    PointInvalid,

    /// <summary>Neither a point nor an address text.</summary>
    TextRequired,
}

/// <summary>SPEC "Manzillar va xarita" → "Maydonlar" and the delivery fee rule.</summary>
public static class AddressRules
{
    public static AddressProblem? Check(Address address, AddressAuthor author)
    {
        ArgumentNullException.ThrowIfNull(address);
        if ((address.Lat is null) != (address.Lng is null)
            || address.Lat is < -90 or > 90
            || address.Lng is < -180 or > 180)
        {
            return AddressProblem.PointInvalid;
        }

        if (address.HasPoint)
        {
            return null;
        }

        if (address.Kind == AddressKind.Shared || author == AddressAuthor.Customer)
        {
            return AddressProblem.PointRequired;
        }

        return string.IsNullOrWhiteSpace(address.AddressText) ? AddressProblem.TextRequired : null;
    }

    /// <summary>A shared address has its own fee; a personal one takes the cook's default fee.</summary>
    public static long DeliveryFee(Address address, long cookDefaultDeliveryFee)
    {
        ArgumentNullException.ThrowIfNull(address);
        return address.Kind == AddressKind.Shared ? address.DeliveryFee ?? 0 : cookDefaultDeliveryFee;
    }
}
