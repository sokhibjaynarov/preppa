using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Auth;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Orders;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Cooks;

public sealed record CookMenuResponse(long Id, DateOnly Date, DateTimeOffset DeadlineAt, MenuStatus Status);

public sealed record CookOrderResponse(
    long Id,
    long MenuId,
    long CookCustomerId,
    long OfficeId,
    OrderStatus Status,
    long Total,
    PaidStatus PaidStatus);

public sealed record CookCustomerResponse(long Id, long UserId, string FirstName, string? Phone, long? OfficeId);

public static class CookReadEndpoints
{
    /// <summary>
    /// <c>GET /api/cook/{menus|orders|customers}/{id}</c>. Plain tenant queries (no <c>IgnoreQueryFilters</c>):
    /// another cook's id is not found, so it answers 404.
    /// </summary>
    public static IEndpointRouteBuilder MapCookReadEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/cook").RequireCookTenant();

        group.MapGet("menus/{id:long}", async Task<Results<Ok<CookMenuResponse>, NotFound>> (
            long id, OshpazimDbContext db, CancellationToken cancellationToken) =>
        {
            var menu = await db.DailyMenus
                .Where(m => m.Id == id)
                .Select(m => new CookMenuResponse(m.Id, m.Date, m.DeadlineAt, m.Status))
                .SingleOrDefaultAsync(cancellationToken);
            return menu is null ? TypedResults.NotFound() : TypedResults.Ok(menu);
        });

        group.MapGet("orders/{id:long}", async Task<Results<Ok<CookOrderResponse>, NotFound>> (
            long id, OshpazimDbContext db, CancellationToken cancellationToken) =>
        {
            var order = await db.Orders
                .Where(o => o.Id == id)
                .Select(o => new CookOrderResponse(o.Id, o.MenuId, o.CookCustomerId, o.OfficeId, o.Status, o.Total, o.PaidStatus))
                .SingleOrDefaultAsync(cancellationToken);
            return order is null ? TypedResults.NotFound() : TypedResults.Ok(order);
        });

        group.MapGet("customers/{id:long}", async Task<Results<Ok<CookCustomerResponse>, NotFound>> (
            long id, OshpazimDbContext db, CancellationToken cancellationToken) =>
        {
            var customer = await db.CookCustomers
                .Where(c => c.Id == id)
                .Select(c => new CookCustomerResponse(c.Id, c.UserId, c.User.FirstName, c.User.Phone, c.OfficeId))
                .SingleOrDefaultAsync(cancellationToken);
            return customer is null ? TypedResults.NotFound() : TypedResults.Ok(customer);
        });

        return endpoints;
    }
}
