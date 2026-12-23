using System.Text.Json;
using Preppa.Domain.Delivery;
using Preppa.Domain.Orders;

namespace Preppa.Domain.Tests.Delivery;

/// <summary>
/// 19-qadam "Yetkazish shartlari": the fee of an order from the cook's terms (<see cref="DeliveryRules.Quote"/>), the
/// straight-line distance and the rounding. The cases in <c>tests/fixtures/delivery-quote.json</c> are shared with the
/// Mini App's <c>quote()</c> and <c>kmBetween()</c>, so the cart and the cook's order form show what the server charges.
/// </summary>
public sealed class DeliveryRulesTests
{
    public static TheoryData<string> Cases()
    {
        var data = new TheoryData<string>();
        foreach (var item in Vectors().GetProperty("cases").EnumerateArray())
        {
            data.Add(item.GetProperty("name").GetString()!);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void SharedVector(string name)
    {
        var item = Vectors().GetProperty("cases").EnumerateArray().Single(row => row.GetProperty("name").GetString() == name);
        var t = item.GetProperty("terms");
        var terms = new DeliveryTerms
        {
            Mode = Enum.Parse<DeliveryMode>(t.GetProperty("mode").GetString()!, ignoreCase: true),
            FixedFee = Long(t, "fixedFee") ?? 0,
            BaseFee = Long(t, "baseFee") ?? 0,
            PerKmFee = Long(t, "perKmFee") ?? 0,
            MaxRadiusKm = Dec(t, "maxRadiusKm"),
            FreeFromSubtotal = Long(t, "freeFromSubtotal"),
            FreeFromPortions = (int?)Long(t, "freeFromPortions"),
            FreeWithinKm = Dec(t, "freeWithinKm"),
            PickupEnabled = t.TryGetProperty("pickupEnabled", out var pickup) && pickup.GetBoolean(),
            PickupText = "Amir Temur 12",
        };
        var r = item.GetProperty("request");
        var request = new DeliveryRequest(
            r.TryGetProperty("pickup", out var wantsPickup) && wantsPickup.GetBoolean(),
            Dec(r, "distanceKm"),
            Long(r, "subtotal")!.Value,
            (int)Long(r, "portions")!.Value,
            Long(r, "manualFee"));

        var quote = DeliveryRules.Quote(terms, request);

        var e = item.GetProperty("expect");
        Assert.Equal(e.GetProperty("kind").GetString(), Snake(quote.Kind.ToString()));
        Assert.Equal(e.GetProperty("fee").GetInt64(), quote.Fee);
        Assert.Equal(e.TryGetProperty("freeBy", out var freeBy) ? freeBy.GetString() : null, quote.FreeBy is { } by ? Snake(by.ToString()) : null);
        Assert.Equal(e.TryGetProperty("customerPaysDriver", out var pays) && pays.GetBoolean(), quote.CustomerPaysDriver);
        if (e.TryGetProperty("taxi", out var taxi) && taxi.GetBoolean() || quote.Kind == DeliveryQuoteKind.Taxi)
        {
            Assert.Equal(OrderFulfillment.Taxi, quote.Fulfillment);
        }
    }

    [Fact]
    public void Pickup_IsAPickupOrder_WithNoFee()
    {
        var quote = DeliveryRules.Quote(Pickup(), new DeliveryRequest(true, null, 50_000, 2));
        Assert.Equal(OrderFulfillment.Pickup, quote.Fulfillment);
        Assert.True(quote.Accepted);
    }

    [Fact]
    public void FreeMode_IsAnOrdinaryDelivery()
    {
        var quote = DeliveryRules.Quote(new DeliveryTerms { Mode = DeliveryMode.Free }, new DeliveryRequest(false, 1.5m, 1, 1));
        Assert.Equal(OrderFulfillment.Delivery, quote.Fulfillment);
        Assert.Equal(1.5m, quote.DistanceKm);
    }

    [Theory]
    [InlineData(DeliveryQuoteKind.Outside)]
    [InlineData(DeliveryQuoteKind.NeedsPoint)]
    [InlineData(DeliveryQuoteKind.PickupUnavailable)]
    public void Refusals_AreNotAccepted(DeliveryQuoteKind kind) =>
        Assert.False(new DeliveryQuote(kind, 0, null, false, null, OrderFulfillment.Delivery).Accepted);

    public static TheoryData<string> Distances()
    {
        var data = new TheoryData<string>();
        foreach (var item in Vectors().GetProperty("distances").EnumerateArray())
        {
            data.Add(item.GetProperty("name").GetString()!);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Distances))]
    public void Distance_IsHaversine_RoundedToATenth(string name)
    {
        var item = Vectors().GetProperty("distances").EnumerateArray().Single(row => row.GetProperty("name").GetString() == name);
        double Of(string point, string axis) => item.GetProperty(point).GetProperty(axis).GetDouble();

        Assert.Equal(item.GetProperty("km").GetDecimal(), DeliveryRules.DistanceKm(Of("from", "lat"), Of("from", "lng"), Of("to", "lat"), Of("to", "lng")));
    }

    [Fact]
    public void Distance_FromTheKitchen_NeedsBothPoints()
    {
        var terms = new DeliveryTerms { Mode = DeliveryMode.Distance, KitchenLat = 41.3111, KitchenLng = 69.2797 };
        Assert.Equal(3.8m, DeliveryRules.DistanceKm(terms, 41.3262, 69.2385));
        Assert.Null(DeliveryRules.DistanceKm(terms, null, null));
        Assert.Null(DeliveryRules.DistanceKm(new DeliveryTerms { Mode = DeliveryMode.Fixed }, 41.3262, 69.2385));
    }

    [Theory]
    [InlineData("16400", 16_400)]
    [InlineData("16449.99", 16_400)]
    [InlineData("16450", 16_500)]
    [InlineData("16451", 16_500)]
    [InlineData("49", 0)]
    [InlineData("50", 100)]
    public void Round100_IsNearest_HalfUp(string amount, long expected) =>
        Assert.Equal(expected, DeliveryRules.Round100(decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void Portions_AreTheSumOfLineQuantities_ASetCountsOnce() =>
        Assert.Equal(5, DeliveryRules.Portions([2, 1, 2]));

    [Fact]
    public void Check_AcceptsAFullDistanceSetup() =>
        Assert.Empty(DeliveryRules.Check(new DeliveryTerms
        {
            Mode = DeliveryMode.Distance, BaseFee = 10_000, PerKmFee = 2_000, MaxRadiusKm = 7, KitchenLat = 41.3, KitchenLng = 69.2,
            FreeFromPortions = 5, FreeFromSubtotal = 100_000, FreeWithinKm = 2, PickupEnabled = true, PickupText = "Amir Temur 12",
        }));

    [Fact]
    public void Check_DistanceNeedsTheKitchenPoint() =>
        Assert.Contains("kitchen", DeliveryRules.Check(new DeliveryTerms { Mode = DeliveryMode.Distance, BaseFee = 1, PerKmFee = 1 }).Keys);

    [Fact]
    public void Check_FreeWithinKmNeedsTheKitchenPoint() =>
        Assert.Contains("kitchen", DeliveryRules.Check(new DeliveryTerms { Mode = DeliveryMode.Fixed, FixedFee = 1, FreeWithinKm = 2 }).Keys);

    [Fact]
    public void Check_PickupNeedsItsAddress() =>
        Assert.Contains("pickupText", DeliveryRules.Check(new DeliveryTerms { Mode = DeliveryMode.Free, PickupEnabled = true, PickupText = " " }).Keys);

    [Theory]
    [InlineData("fixedFee")]
    [InlineData("baseFee")]
    [InlineData("perKmFee")]
    [InlineData("maxRadiusKm")]
    [InlineData("freeFromSubtotal")]
    [InlineData("freeFromPortions")]
    [InlineData("freeWithinKm")]
    [InlineData("kitchen")]
    public void Check_RefusesValuesOutOfRange(string field)
    {
        var terms = new DeliveryTerms { Mode = DeliveryMode.Distance, KitchenLat = 41.3, KitchenLng = 69.2 };
        switch (field)
        {
            case "fixedFee": terms.FixedFee = DeliveryRules.MaxFee + 1; break;
            case "baseFee": terms.BaseFee = -1; break;
            case "perKmFee": terms.PerKmFee = DeliveryRules.MaxPerKmFee + 1; break;
            case "maxRadiusKm": terms.MaxRadiusKm = 0.4m; break;
            case "freeFromSubtotal": terms.FreeFromSubtotal = 0; break;
            case "freeFromPortions": terms.FreeFromPortions = DeliveryRules.MaxPortions + 1; break;
            case "freeWithinKm": terms.FreeWithinKm = 100.1m; break;
            case "kitchen": terms.KitchenLat = 91; break;
        }

        Assert.Contains(field, DeliveryRules.Check(terms).Keys);
    }

    private static DeliveryTerms Pickup() => new() { Mode = DeliveryMode.Fixed, FixedFee = 8_000, PickupEnabled = true, PickupText = "Amir Temur 12" };

    private static JsonElement Vectors() =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "delivery-quote.json"))).RootElement;

    private static long? Long(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null ? value.GetInt64() : null;

    private static decimal? Dec(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null ? value.GetDecimal() : null;

    private static string Snake(string pascal) =>
        string.Concat(pascal.Select((c, i) => char.IsUpper(c) && i > 0 ? "_" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));
}
