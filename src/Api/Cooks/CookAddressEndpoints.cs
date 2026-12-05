using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Addresses;
using Oshpazim.Api.Auth;
using Oshpazim.Domain.Bonuses;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Cooks;

/// <summary>A shared address (SPEC "Manzillar va xarita"): the point is required; contact and fee are the cook's.</summary>
public sealed record AddressRequest(
    string? Name, double? Lat, double? Lng, string? AddressText, string? Entrance, string? Floor, string? Apartment,
    string? Landmark, string? Note, string? ContactName, string? ContactPhone, long DeliveryFee)
{
    public AddressFields Fields => new(Name, Lat, Lng, AddressText, Entrance, Floor, Apartment, Landmark, Note);
}

public sealed record AddressResponse(
    long Id, string Name, double? Lat, double? Lng, string? AddressText, string? Entrance, string? Floor, string? Apartment,
    string? Landmark, string? Note, string? ContactName, string? ContactPhone, long DeliveryFee, bool Active);

/// <param name="AddressId">Null: the rule applies to all of the cook's addresses.</param>
/// <param name="GiftText">Gift rules only: what each customer gets (e.g. "Kompot").</param>
/// <param name="DiscountPercent">Discount rules only: 1–100.</param>
public sealed record BonusRuleRequest(
    long? AddressId, BonusType Type, int Threshold, string? GiftText, int? DiscountPercent, bool? Active);

public sealed record BonusRuleResponse(
    long Id, long? AddressId, BonusType Type, int Threshold, string? GiftText, int? DiscountPercent, bool Active);

/// <summary>
/// Shared addresses (SPEC "Oshpaz paneli" 7; personal ones are never here: their ids are 404) and their bonus rules ("Bonuslar"). Addresses are archived (inactive), never
/// deleted: orders point at them. Bonus rules are switched off with <c>active = false</c>; the bonus itself is
/// applied once, when the deadline closes the menu (step 7).
/// Rule values (jsonb): free delivery — null, gift — <c>{"text": …}</c>, discount — <c>{"percent": 1–100}</c>.
/// </summary>
public static class CookAddressEndpoints
{
    public const int MaxName = 100;
    public const int MaxText = 300;
    public const long MaxDeliveryFee = 1_000_000;
    public const int MaxGiftText = 100;

    public static IEndpointRouteBuilder MapCookAddressEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var addresses = endpoints.MapGroup("/api/cook/addresses").RequireCookTenant();

        addresses.MapGet("", async (bool? active, OshpazimDbContext db, CookViewer viewer, CancellationToken cancellationToken) =>
        {
            var wanted = active ?? true;
            var rows = await Shared(db).AsNoTracking().Where(address => address.Active == wanted)
                .OrderBy(address => address.Name).ToListAsync(cancellationToken);
            return TypedResults.Ok(rows.Select(address => ToResponse(address, viewer)).ToList());
        });

        addresses.MapGet("{id:long}", async Task<Results<Ok<AddressResponse>, NotFound>> (
            long id, OshpazimDbContext db, CookViewer viewer, CancellationToken cancellationToken) =>
            await Shared(db).AsNoTracking().FirstOrDefaultAsync(address => address.Id == id, cancellationToken) is { } address
                ? TypedResults.Ok(ToResponse(address, viewer))
                : TypedResults.NotFound());

        addresses.MapPost("", async Task<Results<Created<AddressResponse>, ValidationProblem, ProblemHttpResult>> (
            AddressRequest request, ClaimsPrincipal user, OshpazimDbContext db, CookViewer viewer, CancellationToken cancellationToken) =>
        {
            var (errors, phone) = Validate(request);
            if (errors is not null)
            {
                return TypedResults.ValidationProblem(errors);
            }

            var address = new Address { CookId = user.GetCookId(), Kind = AddressKind.Shared, Name = string.Empty };
            Apply(address, request, phone);
            if (AddressInput.Problem(address, AddressAuthor.Cook) is { } problem)
            {
                return problem;
            }

            db.Addresses.Add(address);
            await db.SaveChangesAsync(cancellationToken);
            return TypedResults.Created($"/api/cook/addresses/{address.Id}", ToResponse(address, viewer));
        });

        addresses.MapPut("{id:long}", async Task<Results<Ok<AddressResponse>, NotFound, ValidationProblem, ProblemHttpResult>> (
            long id, AddressRequest request, OshpazimDbContext db, CookViewer viewer, CancellationToken cancellationToken) =>
        {
            var (errors, phone) = Validate(request);
            if (errors is not null)
            {
                return TypedResults.ValidationProblem(errors);
            }

            var address = await Shared(db).FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
            if (address is null)
            {
                return TypedResults.NotFound();
            }

            // Orders keep their own address_snapshot: editing changes only new orders (SPEC acceptance Q4).
            Apply(address, request, phone);
            if (AddressInput.Problem(address, AddressAuthor.Cook) is { } problem)
            {
                return problem;
            }

            await db.SaveChangesAsync(cancellationToken);
            return TypedResults.Ok(ToResponse(address, viewer));
        });

        addresses.MapPost("{id:long}/archive", (long id, OshpazimDbContext db, CookViewer viewer, CancellationToken cancellationToken) =>
            SetActiveAsync(id, active: false, db, viewer, cancellationToken));
        addresses.MapPost("{id:long}/restore", (long id, OshpazimDbContext db, CookViewer viewer, CancellationToken cancellationToken) =>
            SetActiveAsync(id, active: true, db, viewer, cancellationToken));

        var rules = endpoints.MapGroup("/api/cook/bonus-rules").RequireCookTenant();

        rules.MapGet("", async (OshpazimDbContext db, CancellationToken cancellationToken) =>
        {
            var rows = await db.BonusRules.AsNoTracking()
                .OrderBy(rule => rule.AddressId).ThenBy(rule => rule.Type).ThenBy(rule => rule.Threshold)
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

    private static async Task<Results<Ok<AddressResponse>, NotFound>> SetActiveAsync(
        long id, bool active, OshpazimDbContext db, CookViewer viewer, CancellationToken cancellationToken)
    {
        var address = await Shared(db).FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (address is null)
        {
            return TypedResults.NotFound();
        }

        address.Active = active;
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(ToResponse(address, viewer));
    }

    /// <summary>The cook's shared addresses: personal ones (customers') are never reachable here.</summary>
    internal static IQueryable<Address> Shared(OshpazimDbContext db) => db.Addresses.Where(address => address.Kind == AddressKind.Shared);

    private static (Dictionary<string, string[]>? Errors, string? Phone) Validate(AddressRequest request)
    {
        var errors = AddressInput.Validate(request.Fields) ?? [];
        if (request.ContactName is { Length: > MaxText })
        {
            errors["contactName"] = [$"At most {MaxText} characters."];
        }

        if (request.DeliveryFee is < 0 or > MaxDeliveryFee)
        {
            errors["deliveryFee"] = [$"0–{MaxDeliveryFee} so'm."];
        }

        string? phone = null;
        if (!string.IsNullOrWhiteSpace(request.ContactPhone) && !PhoneNumber.TryNormalize(request.ContactPhone, out phone))
        {
            errors["contactPhone"] = ["Not a phone number."];
        }

        return (errors.Count > 0 ? errors : null, phone);
    }

    private static void Apply(Address address, AddressRequest request, string? phone)
    {
        AddressInput.Apply(address, request.Fields);
        address.ContactName = Clean(request.ContactName);
        address.ContactPhone = phone;
        address.DeliveryFee = request.DeliveryFee;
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

        // A plain tenant query: another cook's address is not found.
        // Bonuses are for shared addresses only (SPEC "Bonuslar").
        if (request.AddressId is long addressId && !await Shared(db).AnyAsync(address => address.Id == addressId, cancellationToken))
        {
            errors["addressId"] = ["Unknown address."];
        }

        return errors.Count > 0 ? errors : null;
    }

    private static void Apply(BonusRule rule, BonusRuleRequest request)
    {
        rule.AddressId = request.AddressId;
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

    /// <summary>A shared address: never hidden; its contact phone masked for a support admin acting as the cook.</summary>
    private static AddressResponse ToResponse(Address address, CookViewer viewer) => new(
        address.Id, address.Name, address.Lat, address.Lng, address.AddressText, address.Entrance, address.Floor, address.Apartment,
        address.Landmark, address.Note, address.ContactName, viewer.Phone(address.ContactPhone), address.DeliveryFee ?? 0, address.Active);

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

        return new BonusRuleResponse(rule.Id, rule.AddressId, rule.Type, rule.Threshold, giftText, percent, rule.Active);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
