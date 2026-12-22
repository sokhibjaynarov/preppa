using Preppa.Domain.Orders;

namespace Preppa.Domain.Delivery;

/// <summary>What the order asks for: pickup or delivery, the distance from the kitchen (already rounded), the food.</summary>
/// <param name="ManualFee">The cook's own fee for an address without a point in distance mode (phone orders only).</param>
public sealed record DeliveryRequest(bool Pickup, decimal? DistanceKm, long Subtotal, int Portions, long? ManualFee = null);

public enum DeliveryQuoteKind
{
    Fee,
    Free,
    Taxi,
    Pickup,
    Outside,
    NeedsPoint,
    PickupUnavailable,
}

/// <summary>Why a delivery is free.</summary>
public enum FreeDeliveryReason
{
    /// <summary>The cook's mode is <see cref="DeliveryMode.Free"/>.</summary>
    Cook,
    Subtotal,
    Portions,
    Distance,
}

/// <summary>The fee of one order and how it is fulfilled; refusals (<see cref="Accepted"/> false) place no order.</summary>
public sealed record DeliveryQuote(DeliveryQuoteKind Kind, long Fee, FreeDeliveryReason? FreeBy, bool CustomerPaysDriver, decimal? DistanceKm, OrderFulfillment Fulfillment)
{
    public bool Accepted => Kind is not (DeliveryQuoteKind.Outside or DeliveryQuoteKind.NeedsPoint or DeliveryQuoteKind.PickupUnavailable);
}

/// <summary>
/// The delivery fee from the cook's terms (19-qadam). The Mini App's <c>delivery/terms.ts</c> follows the same steps
/// (shared cases in <c>tests/fixtures/delivery-quote.json</c>); the server's result is final.
/// </summary>
public static class DeliveryRules
{
    public const long MaxFee = 1_000_000;
    public const long MaxPerKmFee = 100_000;
    public const int MaxPortions = 1000;
    public const decimal MinKm = 0.5m;
    public const decimal MaxKm = 100m;
    public const int MaxTextLength = 200;

    private const double EarthRadiusKm = 6371.0088;

    /// <summary>Straight-line (haversine) km, rounded to 0.1 km: every rule and screen uses this rounded value.</summary>
    public static decimal DistanceKm(double lat1, double lng1, double lat2, double lng2)
    {
        static double Rad(double degrees) => degrees * Math.PI / 180;
        var dLat = Rad(lat2 - lat1);
        var dLng = Rad(lng2 - lng1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) + Math.Cos(Rad(lat1)) * Math.Cos(Rad(lat2)) * Math.Sin(dLng / 2) * Math.Sin(dLng / 2);
        var km = 2 * EarthRadiusKm * Math.Asin(Math.Min(1, Math.Sqrt(a)));
        return decimal.Round((decimal)km, 1, MidpointRounding.AwayFromZero);
    }

    /// <summary>Km from the kitchen to a point; null when either point is missing.</summary>
    public static decimal? DistanceKm(DeliveryTerms terms, double? lat, double? lng) =>
        terms.KitchenLat is { } kLat && terms.KitchenLng is { } kLng && lat is { } pLat && lng is { } pLng ? DistanceKm(kLat, kLng, pLat, pLng) : null;

    /// <summary>Whether the distance matters for these terms (a radius, a per-km fee or a km condition).</summary>
    public static bool UsesDistance(DeliveryTerms terms) => terms.Mode == DeliveryMode.Distance || terms.FreeWithinKm is not null;

    /// <summary>
    /// Whether the fee is the one the cook types: distance terms and no distance to compute it from (an address without a map
    /// point). Everywhere else a typed fee is ignored.
    /// </summary>
    public static bool TakesTypedFee(DeliveryTerms terms, decimal? distanceKm) => terms.Mode == DeliveryMode.Distance && distanceKm is null;

    /// <summary>To the nearest 100 so'm, half up (16 450 → 16 500).</summary>
    public static long Round100(decimal amount) => (long)(decimal.Round(amount / 100m, 0, MidpointRounding.AwayFromZero) * 100m);

    /// <summary>Portions of an order: the sum of its line quantities (a set counts once).</summary>
    public static int Portions(IEnumerable<int> quantities) => quantities.Sum();

    public static DeliveryQuote Quote(DeliveryTerms terms, DeliveryRequest request)
    {
        var km = request.DistanceKm;
        if (request.Pickup)
        {
            return terms.PickupEnabled
                ? new DeliveryQuote(DeliveryQuoteKind.Pickup, 0, null, false, null, OrderFulfillment.Pickup)
                : new DeliveryQuote(DeliveryQuoteKind.PickupUnavailable, 0, null, false, null, OrderFulfillment.Pickup);
        }

        var fulfillment = terms.Mode == DeliveryMode.Taxi ? OrderFulfillment.Taxi : OrderFulfillment.Delivery;
        if (TakesTypedFee(terms, km))
        {
            return request.ManualFee is { } manual
                ? new DeliveryQuote(DeliveryQuoteKind.Fee, manual, null, false, null, fulfillment)
                : new DeliveryQuote(DeliveryQuoteKind.NeedsPoint, 0, null, false, null, fulfillment);
        }

        if (terms.Mode == DeliveryMode.Distance && terms.MaxRadiusKm is { } radius && km > radius)
        {
            return new DeliveryQuote(DeliveryQuoteKind.Outside, 0, null, false, km, fulfillment);
        }

        if (terms.Mode == DeliveryMode.Free)
        {
            return new DeliveryQuote(DeliveryQuoteKind.Free, 0, FreeDeliveryReason.Cook, false, km, fulfillment);
        }

        FreeDeliveryReason? freeBy =
            terms.FreeFromSubtotal is { } subtotal && request.Subtotal >= subtotal ? FreeDeliveryReason.Subtotal
            : terms.FreeFromPortions is { } portions && request.Portions >= portions ? FreeDeliveryReason.Portions
            : terms.FreeWithinKm is { } within && km is { } d && d <= within ? FreeDeliveryReason.Distance
            : null;
        if (freeBy is not null)
        {
            return new DeliveryQuote(DeliveryQuoteKind.Free, 0, freeBy, false, km, fulfillment);
        }

        return terms.Mode switch
        {
            DeliveryMode.Fixed => new DeliveryQuote(DeliveryQuoteKind.Fee, terms.FixedFee, null, false, km, fulfillment),
            DeliveryMode.Distance => new DeliveryQuote(DeliveryQuoteKind.Fee, Round100(terms.BaseFee + terms.PerKmFee * km!.Value), null, false, km, fulfillment),
            _ => new DeliveryQuote(DeliveryQuoteKind.Taxi, 0, null, true, km, fulfillment),
        };
    }

    /// <summary>The problems of the terms by field (camelCase, as the API names them); empty when they can be saved.</summary>
    public static IReadOnlyDictionary<string, string> Check(DeliveryTerms terms)
    {
        var errors = new Dictionary<string, string>();
        void Fee(string field, long value, long max)
        {
            if (value < 0 || value > max)
            {
                errors[field] = $"0 – {max}";
            }
        }

        void Km(string field, decimal? value)
        {
            if (value is { } km && (km < MinKm || km > MaxKm || decimal.Round(km, 1) != km))
            {
                errors[field] = $"{MinKm} – {MaxKm}";
            }
        }

        Fee("fixedFee", terms.FixedFee, MaxFee);
        Fee("baseFee", terms.BaseFee, MaxFee);
        Fee("perKmFee", terms.PerKmFee, MaxPerKmFee);
        Km("maxRadiusKm", terms.MaxRadiusKm);
        Km("freeWithinKm", terms.FreeWithinKm);
        if (terms.FreeFromSubtotal is { } subtotal && (subtotal < 1 || subtotal > 100 * MaxFee))
        {
            errors["freeFromSubtotal"] = "1+";
        }

        if (terms.FreeFromPortions is { } portions && (portions < 1 || portions > MaxPortions))
        {
            errors["freeFromPortions"] = $"1 – {MaxPortions}";
        }

        if (!PointOk(terms.KitchenLat, terms.KitchenLng))
        {
            errors["kitchen"] = "point";
        }
        else if (UsesDistance(terms) && terms.KitchenLat is null)
        {
            errors["kitchen"] = "required";
        }

        if (!PointOk(terms.PickupLat, terms.PickupLng))
        {
            errors["pickupPoint"] = "point";
        }

        if (terms.PickupEnabled && string.IsNullOrWhiteSpace(terms.PickupText))
        {
            errors["pickupText"] = "required";
        }

        foreach (var (field, text) in new[] { ("pickupText", terms.PickupText), ("pickupLandmark", terms.PickupLandmark), ("pickupNote", terms.PickupNote) })
        {
            if (text is { Length: > MaxTextLength })
            {
                errors[field] = $"≤ {MaxTextLength}";
            }
        }

        return errors;
    }

    private static bool PointOk(double? lat, double? lng) =>
        (lat is null) == (lng is null) && (lat is null || lat is >= -90 and <= 90 && lng is >= -180 and <= 180);
}
