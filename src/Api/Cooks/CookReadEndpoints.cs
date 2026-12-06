using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Auth;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Orders;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Cooks;

public sealed record CookOrderResponse(
    long Id,
    long MenuId,
    long CookCustomerId,
    long AddressId,
    OrderStatus Status,
    long Total,
    PaidStatus PaidStatus);

/// <param name="Phone">Masked for a support admin acting as the cook (<see cref="CookViewer.Phone"/>).</param>
/// <param name="ManagedByCook">A phone customer (no Telegram): the cook keeps their personal addresses (plan decision 6).</param>
/// <param name="DebtRemindersEnabled">False: the customer turned the weekly debt reminder off in their Mini App profile.</param>
public sealed record CookCustomerResponse(
    long Id, long UserId, string FirstName, string? Phone, long? AddressId, bool ManagedByCook, bool DebtRemindersEnabled);

public static class CookReadEndpoints
{
    /// <summary>
    /// <c>GET /api/cook/{orders|customers}/{id}</c> (menus: <see cref="CookMenuEndpoints"/>). Plain tenant queries (no <c>IgnoreQueryFilters</c>):
    /// another cook's id is not found, so it answers 404.
    /// </summary>
    public static IEndpointRouteBuilder MapCookReadEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/cook").RequireCookTenant();

        group.MapGet("orders/{id:long}", async Task<Results<Ok<CookOrderResponse>, NotFound>> (
            long id, OshpazimDbContext db, CancellationToken cancellationToken) =>
        {
            var order = await db.Orders
                .Where(o => o.Id == id)
                .Select(o => new CookOrderResponse(o.Id, o.MenuId, o.CookCustomerId, o.AddressId, o.Status, o.Total, o.PaidStatus))
                .SingleOrDefaultAsync(cancellationToken);
            return order is null ? TypedResults.NotFound() : TypedResults.Ok(order);
        });

        group.MapGet("customers/{id:long}", async Task<Results<Ok<CookCustomerResponse>, NotFound>> (
            long id, OshpazimDbContext db, CookViewer viewer, CancellationToken cancellationToken) =>
        {
            var customer = await db.CookCustomers
                .Where(c => c.Id == id)
                .Select(c => new CookCustomerResponse(
                    c.Id, c.UserId, c.User.FirstName, c.User.Phone, c.DefaultAddressId, c.User.TelegramUserId == null, c.DebtRemindersEnabled))
                .SingleOrDefaultAsync(cancellationToken);
            return customer is null ? TypedResults.NotFound() : TypedResults.Ok(customer with { Phone = viewer.Phone(customer.Phone) });
        });

        return endpoints;
    }
}
