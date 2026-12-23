using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Addresses;
using Preppa.Api.Auth;
using Preppa.Api.Http;
using Preppa.Domain;
using Preppa.Domain.Cooks;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Api.Cooks;

/// <summary>A shared address (SPEC "Manzillar va xarita"): the point is required; the contact is the cook's. No fee of its own (19-qadam).</summary>
/// <param name="ClientRequestId">Read only by the creation: sent again, it changes the address it made (<see cref="CreationRequests"/>).</param>
public sealed record AddressRequest(
    string? Name, double? Lat, double? Lng, string? AddressText, string? Entrance, string? Floor, string? Apartment,
    string? Landmark, string? Note, string? ContactName, string? ContactPhone, Guid? ClientRequestId = null)
{
    public AddressFields Fields => new(Name, Lat, Lng, AddressText, Entrance, Floor, Apartment, Landmark, Note);
}

public sealed record AddressResponse(
    long Id, string Name, double? Lat, double? Lng, string? AddressText, string? Entrance, string? Floor, string? Apartment,
    string? Landmark, string? Note, string? ContactName, string? ContactPhone, bool Active);

/// <summary>
/// Shared addresses (SPEC "Oshpaz paneli" 7; personal ones are never here: their ids are 404). Addresses are archived
/// (inactive), never deleted: orders point at them. The fee is the cook's delivery terms for every address (19-qadam).
/// </summary>
public static class CookAddressEndpoints
{
    public const int MaxName = 100;
    public const int MaxText = 300;

    public static IEndpointRouteBuilder MapCookAddressEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var addresses = endpoints.MapGroup("/api/cook/addresses").RequireCookTenant();

        addresses.MapGet("", async (bool? active, PreppaDbContext db, CookViewer viewer, CancellationToken cancellationToken) =>
        {
            var wanted = active ?? true;
            var rows = await Shared(db).AsNoTracking().Where(address => address.Active == wanted)
                .OrderBy(address => address.Name).ToListAsync(cancellationToken);
            return TypedResults.Ok(rows.Select(address => ToResponse(address, viewer)).ToList());
        });

        addresses.MapGet("{id:long}", async Task<Results<Ok<AddressResponse>, NotFound>> (
            long id, PreppaDbContext db, CookViewer viewer, CancellationToken cancellationToken) =>
            await Shared(db).AsNoTracking().FirstOrDefaultAsync(address => address.Id == id, cancellationToken) is { } address
                ? TypedResults.Ok(ToResponse(address, viewer))
                : TypedResults.NotFound());

        addresses.MapPost("", CreateAsync);

        addresses.MapPut("{id:long}", async Task<Results<Ok<AddressResponse>, NotFound, ValidationProblem, ProblemHttpResult>> (
            long id, AddressRequest request, PreppaDbContext db, CookViewer viewer, CancellationToken cancellationToken) =>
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

            return await SaveAsync(address, request, phone, db, cancellationToken) is { } problem
                ? problem
                : TypedResults.Ok(ToResponse(address, viewer));
        });

        addresses.MapPost("{id:long}/archive", (long id, PreppaDbContext db, CookViewer viewer, CancellationToken cancellationToken) =>
            SetActiveAsync(id, active: false, db, viewer, cancellationToken));
        addresses.MapPost("{id:long}/restore", (long id, PreppaDbContext db, CookViewer viewer, CancellationToken cancellationToken) =>
            SetActiveAsync(id, active: true, db, viewer, cancellationToken));

        return endpoints;
    }

    private static async Task<Results<Created<AddressResponse>, Ok<AddressResponse>, ValidationProblem, ProblemHttpResult>> CreateAsync(
        AddressRequest request, ClaimsPrincipal user, PreppaDbContext db, CookViewer viewer, CancellationToken cancellationToken)
    {
        var (errors, phone) = Validate(request);
        if (errors is not null)
        {
            return TypedResults.ValidationProblem(errors);
        }

        if (await RepeatAsync(request, phone, db, viewer, cancellationToken) is { } repeat)
        {
            return repeat;
        }

        var address = new Address
        {
            CookId = user.GetCookId(), Kind = AddressKind.Shared, Name = string.Empty, ClientRequestId = request.ClientRequestId,
        };
        Apply(address, request, phone);
        if (AddressInput.Problem(address, AddressAuthor.Cook) is { } problem)
        {
            return problem;
        }

        if (await RowLimits.NewSharedAddressAsync(db, cancellationToken) is { } limit)
        {
            return limit;
        }

        db.Addresses.Add(address);
        return await CreationRequests.SaveNewAsync(db, cancellationToken)
            ? TypedResults.Created($"/api/cook/addresses/{address.Id}", ToResponse(address, viewer))
            : (await RepeatAsync(request, phone, db, viewer, cancellationToken))!;
    }

    /// <summary>The address an earlier try of this request made, with what the form says now; null when there is none.</summary>
    private static async Task<Results<Created<AddressResponse>, Ok<AddressResponse>, ValidationProblem, ProblemHttpResult>?> RepeatAsync(
        AddressRequest request, string? phone, PreppaDbContext db, CookViewer viewer, CancellationToken cancellationToken)
    {
        if (request.ClientRequestId is not { } requestId
            || await db.Addresses.FirstOrDefaultAsync(row => row.ClientRequestId == requestId, cancellationToken) is not { } address)
        {
            return null;
        }

        if (address.Kind != AddressKind.Shared)
        {
            return AddressInput.RequestIdInUse();
        }

        return await SaveAsync(address, request, phone, db, cancellationToken) is { } problem
            ? problem
            : TypedResults.Ok(ToResponse(address, viewer));
    }

    /// <summary>
    /// Writes the form to a tracked address; a problem saves nothing. Orders keep their own address_snapshot: this changes
    /// only new orders (SPEC acceptance Q4).
    /// </summary>
    private static async Task<ProblemHttpResult?> SaveAsync(
        Address address, AddressRequest request, string? phone, PreppaDbContext db, CancellationToken cancellationToken)
    {
        Apply(address, request, phone);
        if (AddressInput.Problem(address, AddressAuthor.Cook) is { } problem)
        {
            return problem;
        }

        await db.SaveChangesAsync(cancellationToken);
        return null;
    }

    private static async Task<Results<Ok<AddressResponse>, NotFound, ProblemHttpResult>> SetActiveAsync(
        long id, bool active, PreppaDbContext db, CookViewer viewer, CancellationToken cancellationToken)
    {
        var address = await Shared(db).FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (address is null)
        {
            return TypedResults.NotFound();
        }

        if (!address.Active && active && await RowLimits.RestoredSharedAddressAsync(db, cancellationToken) is { } limit)
        {
            return limit;
        }

        address.Active = active;
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(ToResponse(address, viewer));
    }

    /// <summary>The cook's shared addresses: personal ones (customers') are never reachable here.</summary>
    internal static IQueryable<Address> Shared(PreppaDbContext db) => db.Addresses.Where(address => address.Kind == AddressKind.Shared);

    private static (Dictionary<string, string[]>? Errors, string? Phone) Validate(AddressRequest request)
    {
        var errors = AddressInput.Validate(request.Fields) ?? [];
        if (request.ContactName is { Length: > MaxText })
        {
            errors["contactName"] = [$"At most {MaxText} characters."];
        }

        string? phone = null;
        if (!string.IsNullOrWhiteSpace(request.ContactPhone) && !PhoneNumber.TryNormalize(request.ContactPhone, out phone))
        {
            errors["contactPhone"] = ["Not a phone number."];
        }

        CreationRequests.Check(request.ClientRequestId, errors);
        return (errors.Count > 0 ? errors : null, phone);
    }

    private static void Apply(Address address, AddressRequest request, string? phone)
    {
        AddressInput.Apply(address, request.Fields);
        address.ContactName = Clean(request.ContactName);
        address.ContactPhone = phone;
    }

    /// <summary>A shared address: never hidden; its contact phone masked for a support admin acting as the cook.</summary>
    private static AddressResponse ToResponse(Address address, CookViewer viewer) => new(
        address.Id, address.Name, address.Lat, address.Lng, address.AddressText, address.Entrance, address.Floor, address.Apartment,
        address.Landmark, address.Note, address.ContactName, viewer.Phone(address.ContactPhone), address.Active);

    private static string? Clean(string? value) => SingleLine.Of(value);
}
