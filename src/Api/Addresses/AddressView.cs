using Oshpazim.Api.Auth;
using Oshpazim.Api.Deadlines;
using Oshpazim.Domain.Cooks;

namespace Oshpazim.Api.Addresses;

/// <summary>A customer's personal address as the cook sees it (panel only; never in the admin API or owner-bot).</summary>
/// <param name="Hidden">
/// An admin acting as the cook (step 14 plan decision 4): every place field (the name "Uy" too, the point) is null and
/// the Mini App shows "Shaxsiy manzil".
/// </param>
public sealed record PersonalAddressResponse(
    long Id, long CookCustomerId, string? Name, double? Lat, double? Lng, string? AddressText, string? Entrance, string? Floor,
    string? Apartment, string? Landmark, string? Note, bool Active, bool Hidden);

/// <summary>
/// An order's address copy (<c>address_snapshot</c>) as the cook panel shows it, without the contact person: in an order
/// and a delivery stop of the summary.
/// </summary>
/// <param name="Hidden">A personal address and an admin acting as the cook: only <paramref name="Kind"/> is left.</param>
public sealed record CookOrderAddress(
    AddressKind Kind, string? Name, double? Lat, double? Lng, string? AddressText, string? Entrance, string? Floor,
    string? Apartment, string? Landmark, string? Note, bool Hidden);

/// <summary>
/// The one mapper of personal address fields for the cook (plan decision 9). An admin acting as the cook
/// (<see cref="CookViewer.HidesPersonalAddresses"/>) gets none of them.
/// </summary>
internal static class AddressView
{
    public static PersonalAddressResponse ForCook(Address address, CookViewer viewer)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentNullException.ThrowIfNull(viewer);
        return viewer.HidesPersonalAddresses
            ? new(address.Id, address.CookCustomerId ?? 0, null, null, null, null, null, null, null, null, null, address.Active, Hidden: true)
            : new(
                address.Id, address.CookCustomerId ?? 0, address.Name, address.Lat, address.Lng, address.AddressText, address.Entrance,
                address.Floor, address.Apartment, address.Landmark, address.Note, address.Active, Hidden: false);
    }
}

/// <summary>
/// The one mapper of an order's address copy for the cook: orders (<c>orders.address_snapshot</c>) and the summary's
/// delivery stops. Anything but a shared address is hidden from an admin acting as the cook.
/// </summary>
internal static class CookAddressView
{
    public static CookOrderAddress Of(AddressSnapshot snapshot, CookViewer viewer)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return Build(
            snapshot.Kind, snapshot.Name, snapshot.Lat, snapshot.Lng, snapshot.AddressText, snapshot.Entrance, snapshot.Floor,
            snapshot.Apartment, snapshot.Landmark, snapshot.Note, viewer);
    }

    public static CookOrderAddress Of(SummaryAddress stop, CookViewer viewer)
    {
        ArgumentNullException.ThrowIfNull(stop);
        return Build(
            stop.Kind, stop.Name, stop.Lat, stop.Lng, stop.AddressText, stop.Entrance, stop.Floor, stop.Apartment, stop.Landmark,
            stop.Note, viewer);
    }

    /// <summary>Whether <paramref name="viewer"/> gets none of an address's place fields.</summary>
    public static bool Hides(AddressKind kind, CookViewer viewer)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        return kind != AddressKind.Shared && viewer.HidesPersonalAddresses;
    }

    private static CookOrderAddress Build(
        AddressKind kind, string name, double? lat, double? lng, string? addressText, string? entrance, string? floor,
        string? apartment, string? landmark, string? note, CookViewer viewer) =>
        Hides(kind, viewer)
            ? new(kind, null, null, null, null, null, null, null, null, null, Hidden: true)
            : new(kind, name, lat, lng, addressText, entrance, floor, apartment, landmark, note, Hidden: false);
}
