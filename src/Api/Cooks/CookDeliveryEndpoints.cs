using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Auth;
using Oshpazim.Domain.Delivery;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Cooks;

/// <summary>A map point.</summary>
public sealed record DeliveryPoint(double Lat, double Lng);

/// <summary>The cook's pickup offer: where and when to come; the point is public (the cook chooses it).</summary>
public sealed record DeliveryPickup(bool Enabled, string? Text, string? Landmark, string? Note, DeliveryPoint? Point);

/// <summary>
/// The cook's delivery terms (19-qadam "Yetkazish shartlari"), the same for every address. Amounts whole so'm, km to
/// 0.1. <paramref name="Kitchen"/> is the cook's alone: no customer response ever carries it.
/// </summary>
/// <param name="Configured">Saved on purpose (the start checklist step); false: the migrated or missing default.</param>
public sealed record DeliveryTermsResponse(
    DeliveryMode Mode,
    long FixedFee,
    long BaseFee,
    long PerKmFee,
    decimal? MaxRadiusKm,
    DeliveryPoint? Kitchen,
    long? FreeFromSubtotal,
    int? FreeFromPortions,
    decimal? FreeWithinKm,
    DeliveryPickup Pickup,
    bool Configured);

/// <summary>The whole terms, as <see cref="DeliveryTermsResponse"/> without <c>configured</c>.</summary>
public sealed record DeliveryTermsRequest(
    DeliveryMode Mode,
    long FixedFee,
    long BaseFee,
    long PerKmFee,
    decimal? MaxRadiusKm,
    DeliveryPoint? Kitchen,
    long? FreeFromSubtotal,
    int? FreeFromPortions,
    decimal? FreeWithinKm,
    DeliveryPickup? Pickup);

/// <summary>
/// <c>GET/PUT /api/cook/delivery</c>: one row per cook (a missing row reads as fixed 0, not configured). The PUT
/// replaces it whole after <see cref="DeliveryRules.Check"/> (400 ValidationProblem naming the fields); the first save
/// marks it configured. Old orders keep the fee they were placed with.
/// </summary>
public static class CookDeliveryEndpoints
{
    public static IEndpointRouteBuilder MapCookDeliveryEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/cook").RequireCookTenant();

        group.MapGet("delivery", async (ClaimsPrincipal user, OshpazimDbContext db, CancellationToken cancellationToken) =>
            TypedResults.Ok(ToResponse(await db.DeliveryTerms.AsNoTracking().FirstOrDefaultAsync(cancellationToken) ?? DeliveryTerms.Default(user.GetCookId()))));

        group.MapPut("delivery", async Task<Results<Ok<DeliveryTermsResponse>, ValidationProblem>> (
            DeliveryTermsRequest request, ClaimsPrincipal user, OshpazimDbContext db, TimeProvider time, CancellationToken cancellationToken) =>
        {
            var terms = await db.DeliveryTerms.FirstOrDefaultAsync(cancellationToken);
            var candidate = terms ?? DeliveryTerms.Default(user.GetCookId());
            Apply(candidate, request);
            var errors = DeliveryRules.Check(candidate);
            if (!Enum.IsDefined(request.Mode))
            {
                errors = new Dictionary<string, string>(errors) { ["mode"] = "free, fixed, distance or taxi" };
            }

            if (errors.Count > 0)
            {
                db.ChangeTracker.Clear();
                return TypedResults.ValidationProblem(errors.ToDictionary(error => error.Key, error => new[] { error.Value }));
            }

            var now = time.GetUtcNow();
            candidate.ConfiguredAt ??= now;
            candidate.UpdatedAt = now;
            if (terms is null)
            {
                db.DeliveryTerms.Add(candidate);
            }

            await db.SaveChangesAsync(cancellationToken);
            return TypedResults.Ok(ToResponse(candidate));
        });

        return endpoints;
    }

    internal static DeliveryTermsResponse ToResponse(DeliveryTerms terms) => new(
        terms.Mode,
        terms.FixedFee,
        terms.BaseFee,
        terms.PerKmFee,
        terms.MaxRadiusKm,
        Point(terms.KitchenLat, terms.KitchenLng),
        terms.FreeFromSubtotal,
        terms.FreeFromPortions,
        terms.FreeWithinKm,
        new DeliveryPickup(terms.PickupEnabled, terms.PickupText, terms.PickupLandmark, terms.PickupNote, Point(terms.PickupLat, terms.PickupLng)),
        terms.ConfiguredAt is not null);

    internal static DeliveryPoint? Point(double? lat, double? lng) => lat is { } a && lng is { } b ? new DeliveryPoint(a, b) : null;

    private static void Apply(DeliveryTerms terms, DeliveryTermsRequest request)
    {
        static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        terms.Mode = request.Mode;
        terms.FixedFee = request.FixedFee;
        terms.BaseFee = request.BaseFee;
        terms.PerKmFee = request.PerKmFee;
        terms.MaxRadiusKm = request.MaxRadiusKm;
        terms.KitchenLat = request.Kitchen?.Lat;
        terms.KitchenLng = request.Kitchen?.Lng;
        terms.FreeFromSubtotal = request.FreeFromSubtotal;
        terms.FreeFromPortions = request.FreeFromPortions;
        terms.FreeWithinKm = request.FreeWithinKm;
        terms.PickupEnabled = request.Pickup?.Enabled == true;
        terms.PickupText = Clean(request.Pickup?.Text);
        terms.PickupLandmark = Clean(request.Pickup?.Landmark);
        terms.PickupNote = Clean(request.Pickup?.Note);
        terms.PickupLat = request.Pickup?.Point?.Lat;
        terms.PickupLng = request.Pickup?.Point?.Lng;
    }
}
