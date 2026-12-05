using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Oshpazim.Api.Addresses;
using Oshpazim.Api.Auth;
using Oshpazim.Api.Cooks;
using Oshpazim.Api.Telegram;
using Oshpazim.Domain.Cooks;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Customers;

/// <summary>The one mapper from an address to what a customer sees (plan decision 9): never a contact person.</summary>
internal static class CustomerAddressView
{
    public static CustomerAddressResponse From(Address address, long cookDefaultFee, long? defaultAddressId, BonusAddresses? bonuses = null) => new(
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
        AddressRules.DeliveryFee(address, cookDefaultFee),
        address.Id == defaultAddressId,
        address.Kind == AddressKind.Shared && bonuses?.Has(address.Id) == true);

    /// <summary>The addresses with an active bonus rule: the ones named by a rule, or all when a rule names none.</summary>
    public sealed class BonusAddresses(bool all, HashSet<long> ids)
    {
        public bool Has(long addressId) => all || ids.Contains(addressId);
    }

    public static async Task<BonusAddresses> BonusAddressesAsync(OshpazimDbContext db, CancellationToken cancellationToken)
    {
        var named = await db.BonusRules.AsNoTracking().Where(rule => rule.Active).Select(rule => rule.AddressId).ToListAsync(cancellationToken);
        return new BonusAddresses(named.Contains(null), named.OfType<long>().ToHashSet());
    }

    public static Task<long> CookDefaultFeeAsync(OshpazimDbContext db, CancellationToken cancellationToken) =>
        db.Cooks.Select(cook => cook.DefaultDeliveryFee).SingleAsync(cancellationToken);

    /// <summary>The active shared addresses linked to the group of a valid signed ref; none without one.</summary>
    public static async Task<HashSet<long>> GroupSharedIdsAsync(
        OshpazimDbContext db, GroupRefs groupRefs, string? group, CancellationToken cancellationToken)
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
        string? group, ClaimsPrincipal user, OshpazimDbContext db, GroupRefs groupRefs, CancellationToken cancellationToken)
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
        var fee = await CustomerAddressView.CookDefaultFeeAsync(db, cancellationToken);
        var bonuses = await CustomerAddressView.BonusAddressesAsync(db, cancellationToken);
        return TypedResults.Ok(rows.Select(address => CustomerAddressView.From(address, fee, profile?.DefaultAddressId, bonuses)).ToList());
    }

    private static async Task<Results<Created<CustomerAddressResponse>, Ok<CustomerAddressResponse>, ValidationProblem, ProblemHttpResult>> CreateAsync(
        CustomerAddressRequest request, ClaimsPrincipal user, OshpazimDbContext db, CancellationToken cancellationToken)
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

        if (await RepeatAsync(db, profile.Id, requestId, cancellationToken) is { } repeat)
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

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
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
            return await RepeatAsync(db, profile.Id, requestId, cancellationToken)
                ?? CookProblems.Conflict("request_id_in_use", "This request id belongs to another request.");
        }

        // The first address becomes the default: the cart pre-selects it.
        var tracked = await db.CookCustomers.SingleAsync(row => row.Id == profile.Id, cancellationToken);
        tracked.DefaultAddressId ??= address.Id;
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var fee = await CustomerAddressView.CookDefaultFeeAsync(db, cancellationToken);
        return TypedResults.Created(
            $"/api/customer/addresses/{address.Id}", CustomerAddressView.From(address, fee, tracked.DefaultAddressId));
    }

    private static async Task<Results<Ok<CustomerAddressResponse>, NotFound, ValidationProblem, ProblemHttpResult>> UpdateAsync(
        long id, CustomerAddressRequest request, ClaimsPrincipal user, OshpazimDbContext db, CancellationToken cancellationToken)
    {
        var profile = await CustomerSession.ProfileAsync(db, user, cancellationToken);
        var address = profile is null ? null : await OwnAsync(db, profile.Id, id, cancellationToken);
        if (address is null)
        {
            return TypedResults.NotFound();
        }

        if (AddressInput.Validate(request.Fields) is { } errors)
        {
            return TypedResults.ValidationProblem(errors);
        }

        AddressInput.Apply(address, request.Fields);
        if (AddressInput.Problem(address, AddressAuthor.Customer) is { } problem)
        {
            return problem;
        }

        await db.SaveChangesAsync(cancellationToken);
        var fee = await CustomerAddressView.CookDefaultFeeAsync(db, cancellationToken);
        return TypedResults.Ok(CustomerAddressView.From(address, fee, profile!.DefaultAddressId));
    }

    /// <summary>Addresses are never deleted (orders point at them): inactive, and no longer the default.</summary>
    private static async Task<Results<NoContent, NotFound>> DeactivateAsync(
        long id, ClaimsPrincipal user, OshpazimDbContext db, CancellationToken cancellationToken)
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

    private static Task<Address?> OwnAsync(OshpazimDbContext db, long profileId, long id, CancellationToken cancellationToken) =>
        db.Addresses.FirstOrDefaultAsync(
            address => address.Id == id && address.Kind == AddressKind.Personal && address.CookCustomerId == profileId && address.Active,
            cancellationToken);

    /// <summary>The same request again: the address it created (200), if it is this customer's.</summary>
    private static async Task<Results<Created<CustomerAddressResponse>, Ok<CustomerAddressResponse>, ValidationProblem, ProblemHttpResult>?> RepeatAsync(
        OshpazimDbContext db, long profileId, Guid requestId, CancellationToken cancellationToken)
    {
        var existing = await db.Addresses.AsNoTracking()
            .FirstOrDefaultAsync(address => address.ClientRequestId == requestId, cancellationToken);
        if (existing is null)
        {
            return null;
        }

        if (existing.CookCustomerId != profileId)
        {
            return CookProblems.Conflict("request_id_in_use", "This request id belongs to another request.");
        }

        var defaultId = await db.CookCustomers.Where(row => row.Id == profileId).Select(row => row.DefaultAddressId).SingleAsync(cancellationToken);
        var fee = await CustomerAddressView.CookDefaultFeeAsync(db, cancellationToken);
        return TypedResults.Ok(CustomerAddressView.From(existing, fee, defaultId));
    }
}
