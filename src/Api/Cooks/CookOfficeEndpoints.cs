using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Auth;
using Oshpazim.Domain.Bonuses;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Cooks;

public sealed record OfficeRequest(
    string? Name, string? Address, double? Lat, double? Lng, string? FloorNote, string? ContactName,
    string? ContactPhone, long DeliveryFee);

public sealed record OfficeResponse(
    long Id, string Name, string? Address, double? Lat, double? Lng, string? FloorNote, string? ContactName,
    string? ContactPhone, long DeliveryFee, bool Active);

/// <param name="OfficeId">Null: the rule applies to all of the cook's offices.</param>
/// <param name="GiftText">Gift rules only: what each customer gets (e.g. "Kompot").</param>
/// <param name="DiscountPercent">Discount rules only: 1–100.</param>
public sealed record BonusRuleRequest(
    long? OfficeId, BonusType Type, int Threshold, string? GiftText, int? DiscountPercent, bool? Active);

public sealed record BonusRuleResponse(
    long Id, long? OfficeId, BonusType Type, int Threshold, string? GiftText, int? DiscountPercent, bool Active);

/// <summary>
/// Offices (SPEC "Oshpaz paneli" 7) and their bonus rules ("Bonuslar"). Offices are archived (inactive), never
/// deleted: orders point at them. Bonus rules are switched off with <c>active = false</c>; the bonus itself is
/// applied once, when the deadline closes the menu (step 7).
/// Rule values (jsonb): free delivery — null, gift — <c>{"text": …}</c>, discount — <c>{"percent": 1–100}</c>.
/// </summary>
public static class CookOfficeEndpoints
{
    public const int MaxName = 100;
    public const int MaxText = 300;
    public const long MaxDeliveryFee = 1_000_000;
    public const int MaxGiftText = 100;

    public static IEndpointRouteBuilder MapCookOfficeEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var offices = endpoints.MapGroup("/api/cook/offices").RequireCookTenant();

        offices.MapGet("", async (bool? active, OshpazimDbContext db, CancellationToken cancellationToken) =>
        {
            var wanted = active ?? true;
            var rows = await db.Offices.AsNoTracking().Where(office => office.Active == wanted)
                .OrderBy(office => office.Name).ToListAsync(cancellationToken);
            return TypedResults.Ok(rows.Select(ToResponse).ToList());
        });

        offices.MapGet("{id:long}", async Task<Results<Ok<OfficeResponse>, NotFound>> (
            long id, OshpazimDbContext db, CancellationToken cancellationToken) =>
            await db.Offices.AsNoTracking().FirstOrDefaultAsync(office => office.Id == id, cancellationToken) is { } office
                ? TypedResults.Ok(ToResponse(office))
                : TypedResults.NotFound());

        offices.MapPost("", async Task<Results<Created<OfficeResponse>, ValidationProblem>> (
            OfficeRequest request, ClaimsPrincipal user, OshpazimDbContext db, CancellationToken cancellationToken) =>
        {
            var (errors, phone) = Validate(request);
            if (errors is not null)
            {
                return TypedResults.ValidationProblem(errors);
            }

            var office = new Office { CookId = user.GetCookId(), Name = request.Name!.Trim() };
            Apply(office, request, phone);
            db.Offices.Add(office);
            await db.SaveChangesAsync(cancellationToken);
            return TypedResults.Created($"/api/cook/offices/{office.Id}", ToResponse(office));
        });

        offices.MapPut("{id:long}", async Task<Results<Ok<OfficeResponse>, NotFound, ValidationProblem>> (
            long id, OfficeRequest request, OshpazimDbContext db, CancellationToken cancellationToken) =>
        {
            var (errors, phone) = Validate(request);
            if (errors is not null)
            {
                return TypedResults.ValidationProblem(errors);
            }

            var office = await db.Offices.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
            if (office is null)
            {
                return TypedResults.NotFound();
            }

            Apply(office, request, phone);
            await db.SaveChangesAsync(cancellationToken);
            return TypedResults.Ok(ToResponse(office));
        });

        offices.MapPost("{id:long}/archive", (long id, OshpazimDbContext db, CancellationToken cancellationToken) =>
            SetActiveAsync(id, active: false, db, cancellationToken));
        offices.MapPost("{id:long}/restore", (long id, OshpazimDbContext db, CancellationToken cancellationToken) =>
            SetActiveAsync(id, active: true, db, cancellationToken));

        var rules = endpoints.MapGroup("/api/cook/bonus-rules").RequireCookTenant();

        rules.MapGet("", async (OshpazimDbContext db, CancellationToken cancellationToken) =>
        {
            var rows = await db.BonusRules.AsNoTracking()
                .OrderBy(rule => rule.OfficeId).ThenBy(rule => rule.Type).ThenBy(rule => rule.Threshold)
                .ToListAsync(cancellationToken);
            return TypedResults.Ok(rows.Select(ToResponse).ToList());
        });

        rules.MapGet("{id:long}", async Task<Results<Ok<BonusRuleResponse>, NotFound>> (
            long id, OshpazimDbContext db, CancellationToken cancellationToken) =>
            await db.BonusRules.AsNoTracking().FirstOrDefaultAsync(rule => rule.Id == id, cancellationToken) is { } rule
                ? TypedResults.Ok(ToResponse(rule))
                : TypedResults.NotFound());

        rules.MapPost("", async Task<Results<Created<BonusRuleResponse>, ValidationProblem>> (
            BonusRuleRequest request, ClaimsPrincipal user, OshpazimDbContext db, CancellationToken cancellationToken) =>
        {
            if (await ValidateAsync(request, db, cancellationToken) is { } errors)
            {
                return TypedResults.ValidationProblem(errors);
            }

            var rule = new BonusRule { CookId = user.GetCookId() };
            Apply(rule, request);
            db.BonusRules.Add(rule);
            await db.SaveChangesAsync(cancellationToken);
            return TypedResults.Created($"/api/cook/bonus-rules/{rule.Id}", ToResponse(rule));
        });

        rules.MapPut("{id:long}", async Task<Results<Ok<BonusRuleResponse>, NotFound, ValidationProblem>> (
            long id, BonusRuleRequest request, OshpazimDbContext db, CancellationToken cancellationToken) =>
        {
            var rule = await db.BonusRules.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
            if (rule is null)
            {
                return TypedResults.NotFound();
            }

            if (await ValidateAsync(request, db, cancellationToken) is { } errors)
            {
                return TypedResults.ValidationProblem(errors);
            }

            Apply(rule, request);
            await db.SaveChangesAsync(cancellationToken);
            return TypedResults.Ok(ToResponse(rule));
        });

        return endpoints;
    }

    private static async Task<Results<Ok<OfficeResponse>, NotFound>> SetActiveAsync(
        long id, bool active, OshpazimDbContext db, CancellationToken cancellationToken)
    {
        var office = await db.Offices.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (office is null)
        {
            return TypedResults.NotFound();
        }

        office.Active = active;
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(ToResponse(office));
    }

    private static (Dictionary<string, string[]>? Errors, string? Phone) Validate(OfficeRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        if (request.Name?.Trim() is not { Length: > 0 and <= MaxName })
        {
            errors["name"] = [$"1–{MaxName} characters."];
        }

        foreach (var (field, value) in new[]
        {
            ("address", request.Address), ("floorNote", request.FloorNote), ("contactName", request.ContactName),
        })
        {
            if (value is { Length: > MaxText })
            {
                errors[field] = [$"At most {MaxText} characters."];
            }
        }

        if (request.DeliveryFee is < 0 or > MaxDeliveryFee)
        {
            errors["deliveryFee"] = [$"0–{MaxDeliveryFee} so'm."];
        }

        if (request.Lat.HasValue != request.Lng.HasValue
            || request.Lat is < -90 or > 90 || request.Lng is < -180 or > 180)
        {
            errors["lat"] = ["Latitude and longitude come together: −90…90 and −180…180."];
        }

        string? phone = null;
        if (!string.IsNullOrWhiteSpace(request.ContactPhone) && !PhoneNumber.TryNormalize(request.ContactPhone, out phone))
        {
            errors["contactPhone"] = ["Not a phone number."];
        }

        return (errors.Count > 0 ? errors : null, phone);
    }

    private static void Apply(Office office, OfficeRequest request, string? phone)
    {
        office.Name = request.Name!.Trim();
        office.Address = Clean(request.Address);
        office.Lat = request.Lat;
        office.Lng = request.Lng;
        office.FloorNote = Clean(request.FloorNote);
        office.ContactName = Clean(request.ContactName);
        office.ContactPhone = phone;
        office.DeliveryFee = request.DeliveryFee;
    }

    private static async Task<Dictionary<string, string[]>?> ValidateAsync(
        BonusRuleRequest request, OshpazimDbContext db, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        if (!Enum.IsDefined(request.Type))
        {
            errors["type"] = ["Unknown bonus type."];
        }

        if (request.Threshold < 1)
        {
            errors["threshold"] = ["At least 1 order."];
        }

        if (request.Type == BonusType.Gift && request.GiftText?.Trim() is not { Length: > 0 and <= MaxGiftText })
        {
            errors["giftText"] = [$"1–{MaxGiftText} characters."];
        }

        if (request.Type == BonusType.Discount && request.DiscountPercent is not (>= 1 and <= 100))
        {
            errors["discountPercent"] = ["1–100."];
        }

        // A plain tenant query: another cook's office is not found.
        if (request.OfficeId is long officeId && !await db.Offices.AnyAsync(office => office.Id == officeId, cancellationToken))
        {
            errors["officeId"] = ["Unknown office."];
        }

        return errors.Count > 0 ? errors : null;
    }

    private static void Apply(BonusRule rule, BonusRuleRequest request)
    {
        rule.OfficeId = request.OfficeId;
        rule.Type = request.Type;
        rule.Threshold = request.Threshold;
        rule.Active = request.Active ?? true;
        rule.Value = request.Type switch
        {
            BonusType.Gift => new JsonObject { ["text"] = request.GiftText!.Trim() }.ToJsonString(),
            BonusType.Discount => new JsonObject { ["percent"] = request.DiscountPercent!.Value }.ToJsonString(),
            _ => null,
        };
    }

    private static OfficeResponse ToResponse(Office office) => new(
        office.Id, office.Name, office.Address, office.Lat, office.Lng, office.FloorNote, office.ContactName,
        office.ContactPhone, office.DeliveryFee, office.Active);

    internal static BonusRuleResponse ToResponse(BonusRule rule)
    {
        string? giftText = null;
        int? percent = null;
        if (rule.Value is { } value)
        {
            using var json = JsonDocument.Parse(value);
            if (json.RootElement.TryGetProperty("text", out var text))
            {
                giftText = text.GetString();
            }

            if (json.RootElement.TryGetProperty("percent", out var p))
            {
                percent = p.GetInt32();
            }
        }

        return new BonusRuleResponse(rule.Id, rule.OfficeId, rule.Type, rule.Threshold, giftText, percent, rule.Active);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
