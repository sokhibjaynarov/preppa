using Oshpazim.Domain.Cooks;

namespace Oshpazim.Domain.Tests;

/// <summary>SPEC "Manzillar va xarita" → "Maydonlar": a point is required, except on a cook-entered personal address.</summary>
public sealed class AddressRulesTests
{
    private static Address Shared(double? lat = 41.31, double? lng = 69.28, string? text = null) => new()
    {
        Kind = AddressKind.Shared, Name = "IT Park", Lat = lat, Lng = lng, AddressText = text, DeliveryFee = 5_000,
        ContactName = "Aziz", ContactPhone = "+998901112233", Entrance = "2", Floor = "3", Apartment = "301", Landmark = "Bank yonida", Note = "Qo'ng'iroq qiling",
    };

    private static Address Personal(double? lat = 41.31, double? lng = 69.28, string? text = "Chilonzor 5") => new()
    {
        Kind = AddressKind.Personal, CookCustomerId = 7, Name = "Uy", Lat = lat, Lng = lng, AddressText = text,
    };

    [Fact]
    public void CustomerPersonalAddress_WithoutPoint_IsRejected() =>
        Assert.Equal(AddressProblem.PointRequired, AddressRules.Check(Personal(null, null), AddressAuthor.Customer));

    [Fact]
    public void CookEnteredPersonalAddress_WithoutPoint_IsAllowedWithText() =>
        Assert.Null(AddressRules.Check(Personal(null, null), AddressAuthor.Cook));

    [Fact]
    public void CookEnteredPersonalAddress_WithoutPointOrText_IsRejected() =>
        Assert.Equal(AddressProblem.TextRequired, AddressRules.Check(Personal(null, null, "  "), AddressAuthor.Cook));

    [Fact]
    public void SharedAddress_WithoutPoint_IsRejected() =>
        Assert.Equal(AddressProblem.PointRequired, AddressRules.Check(Shared(null, null, "Mirzo Ulug'bek 1"), AddressAuthor.Cook));

    [Theory]
    [InlineData(41.3, null)]
    [InlineData(91.0, 69.0)]
    [InlineData(41.0, -181.0)]
    public void HalfOrOutOfRangePoint_IsInvalid(double? lat, double? lng) =>
        Assert.Equal(AddressProblem.PointInvalid, AddressRules.Check(Personal(lat, lng), AddressAuthor.Cook));

    [Fact]
    public void ValidAddresses_PassTheCheck()
    {
        Assert.Null(AddressRules.Check(Shared(), AddressAuthor.Cook));
        Assert.Null(AddressRules.Check(Personal(), AddressAuthor.Customer));
    }

    [Fact]
    public void DeliveryFee_SharedFromTheAddress_PersonalFromTheCookDefault()
    {
        Assert.Equal(5_000, AddressRules.DeliveryFee(Shared(), cookDefaultDeliveryFee: 12_000));
        Assert.Equal(12_000, AddressRules.DeliveryFee(Personal(), cookDefaultDeliveryFee: 12_000));
    }

    [Fact]
    public void Snapshot_CopiesTheFields_AndKeepsTheContactOnlyOnShared()
    {
        var shared = AddressSnapshot.From(Shared());
        Assert.Equal(
            (AddressKind.Shared, "IT Park", (double?)41.31, (double?)69.28, "2", "3", "301", "Bank yonida", "Qo'ng'iroq qiling", "Aziz", "+998901112233"),
            (shared.Kind, shared.Name, shared.Lat, shared.Lng, shared.Entrance, shared.Floor, shared.Apartment, shared.Landmark, shared.Note, shared.ContactName, shared.ContactPhone));

        var personal = AddressSnapshot.From(WithContact(Personal()));
        Assert.Null(personal.ContactName);
        Assert.Null(personal.ContactPhone);
    }

    private static Address WithContact(Address address)
    {
        address.ContactName = "Aziz";
        address.ContactPhone = "+998901112233";
        return address;
    }

    [Fact]
    public void Snapshot_RoundTripsThroughJson_WithSnakeCaseKeys()
    {
        var snapshot = AddressSnapshot.From(Shared());
        var json = snapshot.ToJson();
        Assert.Contains("\"address_text\"", json, StringComparison.Ordinal);
        Assert.Contains("\"kind\":\"shared\"", json, StringComparison.Ordinal);
        Assert.Equal(snapshot, AddressSnapshot.Parse(json));
    }
}
