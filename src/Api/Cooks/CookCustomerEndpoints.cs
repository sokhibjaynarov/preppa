using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Addresses;
using Preppa.Api.Auth;
using Preppa.Domain;
using Preppa.Domain.Cooks;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Users;

namespace Preppa.Api.Cooks;

/// <param name="AddressId">Optional: one of the cook's active shared addresses.</param>
public sealed record PhoneCustomerRequest(string? Name, string? Phone, long? AddressId);

/// <summary>
/// The cook's customers (SPEC "Mijoz profillari"). A phone customer — someone who does not use Telegram — is added
/// with a name and phone: a new user with no Telegram id plus the profile at this cook, in one save. The profile is
/// merged into the person's Telegram profile later, by the platform, once they verify that phone in the Mini App.
/// The same phone twice at one cook, also at the same moment, is a 409 naming the existing profile.
/// </summary>
public static class CookCustomerEndpoints
{
    public const int MaxName = 100;

    public static IEndpointRouteBuilder MapCookCustomerEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/cook/customers").RequireCookTenant();

        // Step 10: every row carries the customer's debt and limit; sort=debt (and debtOnly) puts debtors first for
        // "Mijozlar va qarzlar"; the default (the order form's picker) stays by name. At most 200 rows (decision 13).
        // A support admin acting as the cook sees phones masked, so the query matches names only: a phone search would
        // tell the digits the mask hides.
        group.MapGet("", async (
            string? query, string? sort, bool? debtOnly, PreppaDbContext db, CookViewer viewer, CancellationToken cancellationToken) =>
        {
            var customers = db.CookCustomers.AsNoTracking().Kept();
            if (!string.IsNullOrWhiteSpace(query))
            {
                var pattern = $"%{EscapeLike(query.Trim())}%";
                customers = viewer.MasksPhones
                    ? customers.Where(customer => EF.Functions.ILike(customer.User.FirstName, pattern, "\\"))
                    : customers.Where(customer =>
                        EF.Functions.ILike(customer.User.FirstName, pattern, "\\")
                        || (customer.User.Phone != null && EF.Functions.ILike(customer.User.Phone, pattern, "\\")));
            }

            return TypedResults.Ok(await CookCustomerDebtEndpoints.ListAsync(
                db, customers, byDebt: string.Equals(sort, "debt", StringComparison.Ordinal), debtOnly == true, viewer, cancellationToken));
        });

        group.MapPost("", async Task<Results<Created<CookCustomerResponse>, ValidationProblem, ProblemHttpResult>> (
            PhoneCustomerRequest request, ClaimsPrincipal user, PreppaDbContext db, CookViewer viewer, CancellationToken cancellationToken) =>
        {
            var errors = new Dictionary<string, string[]>();
            var name = SingleLine.Of(request.Name);
            if (name is not { Length: > 0 and <= MaxName })
            {
                errors["name"] = [$"1–{MaxName} characters."];
            }

            if (!PhoneNumber.TryNormalize(request.Phone, out var phone))
            {
                errors["phone"] = ["Not a phone number."];
            }

            if (request.AddressId is long addressId
                && !await CookAddressEndpoints.Shared(db).AnyAsync(address => address.Id == addressId && address.Active, cancellationToken))
            {
                errors["addressId"] = ["Unknown address."];
            }

            if (errors.Count > 0)
            {
                return TypedResults.ValidationProblem(errors);
            }

            // Find, else create, one request at a time for this phone at this cook.
            var cookId = user.GetCookId();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await PhoneCustomerLock.TakeAsync(db, cookId, phone!, cancellationToken);
            var existing = await db.CookCustomers.Where(customer => customer.User.Phone == phone)
                .Select(customer => (long?)customer.Id).FirstOrDefaultAsync(cancellationToken);
            if (existing is long existingId)
            {
                return CookProblems.Conflict("customer_exists", "This phone is already a customer.", ("existingCustomerId", existingId));
            }

            var profile = new CookCustomer
            {
                CookId = cookId,
                User = new User { FirstName = name!, Phone = phone },
                DefaultAddressId = request.AddressId,
            };
            db.CookCustomers.Add(profile);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return TypedResults.Created(
                $"/api/cook/customers/{profile.Id}",
                new CookCustomerResponse(
                    profile.Id, profile.UserId, name!, viewer.Phone(phone), profile.DefaultAddressId, ManagedByCook: true));
        });

        group.MapGet("{id:long}/addresses", ListAddressesAsync);
        group.MapPost("{id:long}/addresses", CreateAddressAsync);
        group.MapPut("{id:long}/addresses/{addressId:long}", UpdateAddressAsync);
        group.MapPost("{id:long}/addresses/{addressId:long}/deactivate", DeactivateAddressAsync);

        return endpoints;
    }

    /// <summary>The customer's active personal addresses; the cook sees them for any customer.</summary>
    private static async Task<Results<Ok<List<PersonalAddressResponse>>, NotFound>> ListAddressesAsync(
        long id, PreppaDbContext db, CookViewer viewer, CancellationToken cancellationToken)
    {
        if (!await db.CookCustomers.AnyAsync(customer => customer.Id == id, cancellationToken))
        {
            return TypedResults.NotFound();
        }

        var rows = await Personal(db, id).AsNoTracking().Where(address => address.Active)
            .OrderBy(address => address.Name).ThenBy(address => address.Id).ToListAsync(cancellationToken);
        return TypedResults.Ok(rows.Select(address => AddressView.ForCook(address, viewer)).ToList());
    }

    /// <summary>
    /// Only for a phone customer (no Telegram): a Telegram customer keeps their own addresses (plan decision 6). The point
    /// is optional, the text then required. The first address becomes the customer's default.
    /// </summary>
    private static async Task<Results<Created<PersonalAddressResponse>, ValidationProblem, ProblemHttpResult>> CreateAddressAsync(
        long id, AddressFields request, ClaimsPrincipal user, PreppaDbContext db, CookViewer viewer, CancellationToken cancellationToken)
    {
        if (await ManagedProfileAsync(db, id, cancellationToken) is { Problem: { } problem })
        {
            return problem;
        }

        if (AddressInput.Validate(request) is { } errors)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var address = new Address { CookId = user.GetCookId(), Kind = AddressKind.Personal, CookCustomerId = id, Name = string.Empty };
        AddressInput.Apply(address, request);
        if (AddressInput.Problem(address, AddressAuthor.Cook) is { } invalid)
        {
            return invalid;
        }

        if (await RowLimits.NewPhoneCustomerAddressAsync(db, id, cancellationToken) is { } limit)
        {
            return limit;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await ForgottenCustomers.HoldProfileAsync(db, address.CookId, id, cancellationToken))
        {
            return CustomerNotFound();
        }

        db.Addresses.Add(address);
        await db.SaveChangesAsync(cancellationToken);
        await db.CookCustomers.Where(customer => customer.Id == id && customer.DefaultAddressId == null)
            .ExecuteUpdateAsync(set => set.SetProperty(customer => customer.DefaultAddressId, address.Id), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return TypedResults.Created($"/api/cook/customers/{id}/addresses/{address.Id}", AddressView.ForCook(address, viewer));
    }

    private static async Task<Results<Ok<PersonalAddressResponse>, ValidationProblem, ProblemHttpResult>> UpdateAddressAsync(
        long id, long addressId, AddressFields request, PreppaDbContext db, CookViewer viewer, CancellationToken cancellationToken)
    {
        if (await ManagedProfileAsync(db, id, cancellationToken) is { Problem: { } problem })
        {
            return problem;
        }

        if (AddressInput.Validate(request) is { } errors)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var address = await Personal(db, id).FirstOrDefaultAsync(row => row.Id == addressId && row.Active, cancellationToken);
        if (address is null)
        {
            return AddressInput.NotFound();
        }

        // Orders keep their own address_snapshot: editing changes only new orders.
        AddressInput.Apply(address, request);
        if (AddressInput.Problem(address, AddressAuthor.Cook) is { } invalid)
        {
            return invalid;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await ForgottenCustomers.HoldProfileAsync(db, address.CookId, id, cancellationToken))
        {
            return CustomerNotFound();
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return TypedResults.Ok(AddressView.ForCook(address, viewer));
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> DeactivateAddressAsync(
        long id, long addressId, PreppaDbContext db, CancellationToken cancellationToken)
    {
        if (await ManagedProfileAsync(db, id, cancellationToken) is { Problem: { } problem })
        {
            return problem;
        }

        var address = await Personal(db, id).FirstOrDefaultAsync(row => row.Id == addressId, cancellationToken);
        if (address is null)
        {
            return AddressInput.NotFound();
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        address.Active = false;
        await db.SaveChangesAsync(cancellationToken);
        await db.CookCustomers.Where(customer => customer.Id == id && customer.DefaultAddressId == addressId)
            .ExecuteUpdateAsync(set => set.SetProperty(customer => customer.DefaultAddressId, (long?)null), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    internal static IQueryable<Address> Personal(PreppaDbContext db, long customerId) =>
        db.Addresses.Where(address => address.Kind == AddressKind.Personal && address.CookCustomerId == customerId);

    private static ProblemHttpResult CustomerNotFound() => CookProblems.NotFound("customer_not_found", "No such customer.");

    /// <summary>404 for no such customer (another cook's or an erased one too); 409 for a Telegram customer.</summary>
    private static async Task<(bool Found, ProblemHttpResult? Problem)> ManagedProfileAsync(
        PreppaDbContext db, long id, CancellationToken cancellationToken)
    {
        var telegram = await db.CookCustomers.Kept().Where(customer => customer.Id == id)
            .Select(customer => new { customer.User.TelegramUserId })
            .SingleOrDefaultAsync(cancellationToken);
        return telegram switch
        {
            null => (false, CustomerNotFound()),
            { TelegramUserId: not null } => (true, CookProblems.Conflict(
                "customer_manages_addresses", "This customer uses Telegram and keeps their own addresses.")),
            _ => (true, null),
        };
    }

    private static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
}
