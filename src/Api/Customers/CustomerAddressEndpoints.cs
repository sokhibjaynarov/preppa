using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Preppa.Api.Addresses;
using Preppa.Api.Auth;
using Preppa.Api.Cooks;
using Preppa.Api.Telegram;
using Preppa.Domain.Cooks;
using Preppa.Domain.Delivery;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Users;

namespace Preppa.Api.Customers;

/// <summary>The one mapper from an address to what a customer sees (plan decision 9): never a contact person.</summary>
internal static class CustomerAddressView
{
    public static CustomerAddressResponse From(Address address, DeliveryTerms terms, long? defaultAddressId) => new(
        address.Id,
        address.Kind,
        address.Name,
        address.Lat,
        address.Lng,
        address.AddressText,
        address.Entrance,
        address.Floor,
        address.Apartment,
        address.Landmark,
        address.Note,
        address.Id == defaultAddressId,
        DeliveryRules.UsesDistance(terms) ? DeliveryRules.DistanceKm(terms, address.Lat, address.Lng) : null);

    /// <summary>The cook's terms (a missing row: the default), for the distances.</summary>
    public static async Task<DeliveryTerms> TermsAsync(PreppaDbContext db, CancellationToken cancellationToken) =>
        await db.DeliveryTerms.AsNoTracking().FirstOrDefaultAsync(cancellationToken)
            ?? DeliveryTerms.Default(await db.Cooks.Select(cook => cook.Id).SingleAsync(cancellationToken));

    /// <summary>The active shared addresses linked to the group of a valid signed ref; none without one.</summary>
    public static async Task<HashSet<long>> GroupSharedIdsAsync(
        PreppaDbContext db, GroupRefs groupRefs, string? group, CancellationToken cancellationToken)
    {
        if (!groupRefs.TryRead(group, out var groupId))
        {
            return [];
        }

        var ids = await db.GroupAddresses.Where(link => link.GroupId == groupId)
            .Join(db.Addresses.Where(address => address.Active && address.Kind == AddressKind.Shared),
                link => link.AddressId, address => address.Id, (_, address) => address.Id)
            .ToListAsync(cancellationToken);
        return [.. ids];
    }
}

/// <summary>
/// The customer's addresses (SPEC "Manzillar va xarita" → "Mijoz manzili qanday tanlanadi"): their own personal ones
/// (create, edit, deactivate; a point is required), their default, and the shared addresses of the group the Mini App
/// was opened from. The whole list of a cook's shared addresses is never shown. Another customer's address is not
/// found (404).
/// </summary>
public static class CustomerAddressEndpoints
{
    private const string UniqueViolation = "23505";

    public static IEndpointRouteBuilder MapCustomerAddressEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/customer").RequireCustomerTenant();
        group.MapGet("addresses", ListAsync);
        group.MapPost("addresses", CreateAsync);
        group.MapPut("addresses/{id:long}", UpdateAsync);
        group.MapPost("addresses/{id:long}/deactivate", DeactivateAsync);
        return endpoints;
    }

    /// <summary>Own active personal addresses, the default (if shared and active) and the signed group's shared ones.</summary>
    private static async Task<Ok<List<CustomerAddressResponse>>> ListAsync(
        string? group, ClaimsPrincipal user, PreppaDbContext db, GroupRefs groupRefs, CancellationToken cancellationToken)
    {
        var profile = await CustomerSession.ProfileAsync(db, user, cancellationToken);
        var shared = await CustomerAddressView.GroupSharedIdsAsync(db, groupRefs, group, cancellationToken);
        if (profile?.DefaultAddressId is long defaultId)
        {
            shared.Add(defaultId);
        }

        var profileId = profile?.Id;
        var rows = await db.Addresses.AsNoTracking()
            .Where(address => address.Active
                && ((address.Kind == AddressKind.Shared && shared.Contains(address.Id))
                    || (address.Kind == AddressKind.Personal && profileId != null && address.CookCustomerId == profileId)))
            .OrderBy(address => address.Kind == AddressKind.Shared ? 0 : 1).ThenBy(address => address.Name).ThenBy(address => address.Id)
            .ToListAsync(cancellationToken);
        var terms = await CustomerAddressView.TermsAsync(db, cancellationToken);
        return TypedResults.Ok(rows.Select(address => CustomerAddressView.From(address, terms, profile?.DefaultAddressId)).ToList());
    }

    private static async Task<Results<Created<CustomerAddressResponse>, Ok<CustomerAddressResponse>, ValidationProblem, ProblemHttpResult>> CreateAsync(
        CustomerAddressRequest request, ClaimsPrincipal user, PreppaDbContext db, CancellationToken cancellationToken)
    {
        var profile = await CustomerSession.ProfileAsync(db, user, cancellationToken);
        if (profile is null)
        {
            return CustomerProfileEndpoints.ProfileRequired();
        }

        if (request.ClientRequestId is not Guid requestId || requestId == Guid.Empty)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["clientRequestId"] = ["Required."] });
        }

        if (AddressInput.Validate(request.Fields) is { } errors)
        {
            return TypedResults.ValidationProblem(errors);
        }

        if (await RepeatAsync(db, profile, requestId, request.Fields, cancellationToken) is { } repeat)
        {
            return repeat;
        }

        var address = new Address
        {
            CookId = profile.CookId, Kind = AddressKind.Personal, CookCustomerId = profile.Id, Name = string.Empty, ClientRequestId = requestId,
        };
        AddressInput.Apply(address, request.Fields);
        if (AddressInput.Problem(address, AddressAuthor.Customer) is { } problem)
        {
            return problem;
        }

        if (await RowLimits.NewPersonalAddressAsync(db, profile.Id, cancellationToken) is { } limit)
        {
            return limit;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await ForgottenCustomers.HoldProfileAsync(db, profile.CookId, profile.Id, cancellationToken))
        {
            return CustomerSession.Ended();
        }

        db.Addresses.Add(address);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException { SqlState: UniqueViolation })
        {
            // A parallel "Saqlash" with the same request id won.
            await transaction.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            return await RepeatAsync(db, profile, requestId, request.Fields, cancellationToken)
                ?? CookProblems.Conflict("request_id_in_use", "This request id belongs to another request.");
        }

        // The first address becomes the default: the cart pre-selects it.
        var tracked = await db.CookCustomers.SingleAsync(row => row.Id == profile.Id, cancellationToken);
        tracked.DefaultAddressId ??= address.Id;
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var terms = await CustomerAddressView.TermsAsync(db, cancellationToken);
        return TypedResults.Created(
            $"/api/customer/addresses/{address.Id}", CustomerAddressView.From(address, terms, tracked.DefaultAddressId));
    }

    private static async Task<Results<Ok<CustomerAddressResponse>, NotFound, ValidationProblem, ProblemHttpResult>> UpdateAsync(
        long id, CustomerAddressRequest request, ClaimsPrincipal user, PreppaDbContext db, CancellationToken cancellationToken)
    {
        var profile = await CustomerSession.ProfileAsync(db, user, cancellationToken);
        var address = profile is null ? null : await OwnAsync(db, profile.Id, id, cancellationToken);
        if (profile is null || address is null)
        {
            return TypedResults.NotFound();
        }

        if (AddressInput.Validate(request.Fields) is { } errors)
        {
            return TypedResults.ValidationProblem(errors);
        }

        if (await SaveFieldsAsync(db, profile, address, request.Fields, cancellationToken) is { } problem)
        {
            return problem;
        }

        var terms = await CustomerAddressView.TermsAsync(db, cancellationToken);
        return TypedResults.Ok(CustomerAddressView.From(address, terms, profile.DefaultAddressId));
    }

    /// <summary>Addresses are never deleted (orders point at them): inactive, and no longer the default.</summary>
    private static async Task<Results<NoContent, NotFound>> DeactivateAsync(
        long id, ClaimsPrincipal user, PreppaDbContext db, CancellationToken cancellationToken)
    {
        var profile = await CustomerSession.ProfileAsync(db, user, cancellationToken);
        var address = profile is null ? null : await OwnAsync(db, profile.Id, id, cancellationToken);
        if (address is null)
        {
            return TypedResults.NotFound();
        }

        address.Active = false;
        if (profile!.DefaultAddressId == id)
        {
            profile.DefaultAddressId = null;
        }

        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    private static Task<Address?> OwnAsync(PreppaDbContext db, long profileId, long id, CancellationToken cancellationToken) =>
        db.Addresses.FirstOrDefaultAsync(
            address => address.Id == id && address.Kind == AddressKind.Personal && address.CookCustomerId == profileId && address.Active,
            cancellationToken);

    /// <summary>Writes the form's fields to a tracked address of the customer's; a problem saves nothing.</summary>
    private static async Task<ProblemHttpResult?> SaveFieldsAsync(
        PreppaDbContext db, CookCustomer profile, Address address, AddressFields fields, CancellationToken cancellationToken)
    {
        AddressInput.Apply(address, fields);
        if (AddressInput.Problem(address, AddressAuthor.Customer) is { } problem)
        {
            return problem;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await ForgottenCustomers.HoldProfileAsync(db, profile.CookId, profile.Id, cancellationToken))
        {
            return CustomerSession.Ended();
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    /// <summary>
    /// The same request again: the address it created (200), if it is this customer's, with this try's fields. The first
    /// answer was lost and the form may have been corrected since; what it shows now is what the courier must get.
    /// </summary>
    private static async Task<Results<Created<CustomerAddressResponse>, Ok<CustomerAddressResponse>, ValidationProblem, ProblemHttpResult>?> RepeatAsync(
        PreppaDbContext db, CookCustomer profile, Guid requestId, AddressFields fields, CancellationToken cancellationToken)
    {
        var existing = await db.Addresses.FirstOrDefaultAsync(address => address.ClientRequestId == requestId, cancellationToken);
        if (existing is null)
        {
            return null;
        }

        if (existing.CookCustomerId != profile.Id)
        {
            return CookProblems.Conflict("request_id_in_use", "This request id belongs to another request.");
        }

        if (await SaveFieldsAsync(db, profile, existing, fields, cancellationToken) is { } problem)
        {
            return problem;
        }

        var defaultId = await db.CookCustomers.Where(row => row.Id == profile.Id).Select(row => row.DefaultAddressId).SingleAsync(cancellationToken);
        var terms = await CustomerAddressView.TermsAsync(db, cancellationToken);
        return TypedResults.Ok(CustomerAddressView.From(existing, terms, defaultId));
    }
}
