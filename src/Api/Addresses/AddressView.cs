using Oshpazim.Domain.Cooks;

namespace Oshpazim.Api.Addresses;

/// <summary>A customer's personal address as the cook sees it (panel only; never in the admin API or owner-bot).</summary>
public sealed record PersonalAddressResponse(
    long Id, long CookCustomerId, string Name, double? Lat, double? Lng, string? AddressText, string? Entrance, string? Floor,
    string? Apartment, string? Landmark, string? Note, bool Active);

/// <summary>
/// The one mapper of personal address fields for the cook (plan decision 9): when "signed in as the cook" support sessions
/// come (step 14), hiding them happens here.
/// </summary>
internal static class AddressView
{
    public static PersonalAddressResponse ForCook(Address address)
    {
        ArgumentNullException.ThrowIfNull(address);
        return new(
            address.Id, address.CookCustomerId ?? 0, address.Name, address.Lat, address.Lng, address.AddressText, address.Entrance,
            address.Floor, address.Apartment, address.Landmark, address.Note, address.Active);
    }
}
