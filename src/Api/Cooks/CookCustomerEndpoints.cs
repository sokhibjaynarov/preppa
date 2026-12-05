using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Auth;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Cooks;

/// <param name="AddressId">Optional: one of the cook's active addresses.</param>
public sealed record PhoneCustomerRequest(string? Name, string? Phone, long? AddressId);

/// <summary>
/// The cook's customers (SPEC "Mijoz profillari"). A phone customer — someone who does not use Telegram — is added
/// with a name and phone: a new user with no Telegram id plus the profile at this cook, in one save. The profile is
/// merged into the person's Telegram profile later, by the platform, once they verify that phone in the Mini App.
/// The same phone twice at one cook is a 409 naming the existing profile.
/// </summary>
public static class CookCustomerEndpoints
{
    public const int MaxName = 100;

    public static IEndpointRouteBuilder MapCookCustomerEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/cook/customers").RequireCookTenant();

        group.MapGet("", async (string? query, OshpazimDbContext db, CancellationToken cancellationToken) =>
        {
            var customers = db.CookCustomers.AsNoTracking();
            if (!string.IsNullOrWhiteSpace(query))
            {
                var pattern = $"%{EscapeLike(query.Trim())}%";
                customers = customers.Where(customer =>
                    EF.Functions.ILike(customer.User.FirstName, pattern, "\\")
                    || (customer.User.Phone != null && EF.Functions.ILike(customer.User.Phone, pattern, "\\")));
            }

            return TypedResults.Ok(await customers
                .OrderBy(customer => customer.User.FirstName)
                .Take(200)
                .Select(customer => new CookCustomerResponse(
                    customer.Id, customer.UserId, customer.User.FirstName, customer.User.Phone, customer.DefaultAddressId))
                .ToListAsync(cancellationToken));
        });

        group.MapPost("", async Task<Results<Created<CookCustomerResponse>, ValidationProblem, ProblemHttpResult>> (
            PhoneCustomerRequest request, ClaimsPrincipal user, OshpazimDbContext db, CancellationToken cancellationToken) =>
        {
            var errors = new Dictionary<string, string[]>();
            var name = request.Name?.Trim();
            if (name is not { Length: > 0 and <= MaxName })
            {
                errors["name"] = [$"1–{MaxName} characters."];
            }

            if (!PhoneNumber.TryNormalize(request.Phone, out var phone))
            {
                errors["phone"] = ["Not a phone number."];
            }

            if (request.AddressId is long addressId
                && !await db.Addresses.AnyAsync(address => address.Id == addressId && address.Active, cancellationToken))
            {
                errors["addressId"] = ["Unknown address."];
            }

            if (errors.Count > 0)
            {
                return TypedResults.ValidationProblem(errors);
            }

            var existing = await db.CookCustomers.Where(customer => customer.User.Phone == phone)
                .Select(customer => (long?)customer.Id).FirstOrDefaultAsync(cancellationToken);
            if (existing is long existingId)
            {
                return CookProblems.Conflict("customer_exists", "This phone is already a customer.", ("existingCustomerId", existingId));
            }

            var profile = new CookCustomer
            {
                CookId = user.GetCookId(),
                User = new User { FirstName = name!, Phone = phone },
                DefaultAddressId = request.AddressId,
            };
            db.CookCustomers.Add(profile);
            await db.SaveChangesAsync(cancellationToken);
            return TypedResults.Created(
                $"/api/cook/customers/{profile.Id}",
                new CookCustomerResponse(profile.Id, profile.UserId, name!, phone, profile.DefaultAddressId));
        });

        return endpoints;
    }

    private static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
}
