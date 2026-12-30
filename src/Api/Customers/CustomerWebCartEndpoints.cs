using Microsoft.AspNetCore.Http.HttpResults;
using Preppa.Api.Auth;
using Preppa.Api.Store;
using Preppa.Domain.Cooks;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Api.Customers;

/// <param name="Lines">As the visitor chose them; the menu now decides what of it there still is, and at what price.</param>
public sealed record CustomerWebCartResponse(long MenuId, List<WebCartLine> Lines);

/// <summary>The cart a customer filled on the cook's public site (21-qadam). It opens without a profile, as the menu does.</summary>
public static class CustomerWebCartEndpoints
{
    public static IEndpointRouteBuilder MapCustomerWebCartEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGroup("/api/customer/web-carts").RequireCustomerTenant().MapGet("{token}", GetAsync);
        return endpoints;
    }

    private static async Task<Results<Ok<CustomerWebCartResponse>, NotFound>> GetAsync(
        string token, PreppaDbContext db, TimeProvider time, CancellationToken cancellationToken) =>
        await StoreCarts.OpenAsync(db, token, time.GetUtcNow(), cancellationToken) is { } cart
            ? TypedResults.Ok(new CustomerWebCartResponse(cart.MenuId, WebCart.Read(cart.Lines)))
            : TypedResults.NotFound();
}
