using System.Text.Json;
using System.Text.Json.Serialization;

namespace Oshpazim.Domain.Cooks;

/// <summary>
/// The address as it was when the order was placed (or its address changed): <c>orders.address_snapshot</c>, jsonb with
/// snake_case keys. Summaries, packing and delivery lists, the courier page and history read this, so a later edit or
/// deactivation of the address leaves old orders as they were. The customer's phone is never in it (the courier gets
/// <c>users.phone</c>); the contact person is kept only for a shared address.
/// </summary>
public sealed record AddressSnapshot(
    AddressKind Kind,
    string Name,
    double? Lat,
    double? Lng,
    string? AddressText,
    string? Entrance,
    string? Floor,
    string? Apartment,
    string? Landmark,
    string? Note,
    string? ContactName,
    string? ContactPhone)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };

    public static AddressSnapshot From(Address address)
    {
        ArgumentNullException.ThrowIfNull(address);
        var shared = address.Kind == AddressKind.Shared;
        return new AddressSnapshot(
            address.Kind, address.Name, address.Lat, address.Lng, address.AddressText, address.Entrance, address.Floor,
            address.Apartment, address.Landmark, address.Note,
            shared ? address.ContactName : null,
            shared ? address.ContactPhone : null);
    }

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static AddressSnapshot Parse(string json) =>
        JsonSerializer.Deserialize<AddressSnapshot>(json, Json) ?? throw new JsonException("Empty address snapshot.");
}
