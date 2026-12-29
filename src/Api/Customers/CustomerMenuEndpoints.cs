using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Auth;
using Preppa.Api.Cooks;
using Preppa.Domain;
using Preppa.Domain.Cooks;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;
using Preppa.Infrastructure.Images;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Api.Customers;

/// <summary>
/// "Bugungi menyu" (SPEC "Mijoz Mini App'i" 1): a published menu (open, closed or delivered; drafts, scheduled and
/// cancelled menus are not found), its dishes with portions left, and
/// the customer's own live order. Readable without a profile: onboarding starts only when the customer orders.
/// </summary>
public static class CustomerMenuEndpoints
{
    public static IEndpointRouteBuilder MapCustomerMenuEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/customer/menus").RequireCustomerTenant();
        group.MapGet("today", TodayAsync);
        group.MapGet("available", AvailableAsync);
        group.MapGet("{id:long}", GetAsync);
        endpoints.MapGroup("/api/customer").RequireCustomerTenant().MapGet("dishes", DishesAsync);
        return endpoints;
    }

    /// <summary>
    /// The day chips: every published menu from today on (Tashkent, by the server's clock), a later day's as soon as the
    /// cook publishes it, plus an earlier day's menu still taking orders (its deadline extended past midnight).
    /// </summary>
    private static async Task<Ok<CustomerMenuDaysResponse>> AvailableAsync(
        ClaimsPrincipal user, PreppaDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var today = TashkentTime.Today(now);
        var menus = await PublishedMenus.DaysAsync(db, now, cancellationToken);

        // One query for the check marks: the customer's own live orders of these menus (the customer filter scopes it too).
        var profile = await CustomerSession.ProfileAsync(db, user, cancellationToken);
        var ids = menus.Select(menu => menu.Id).ToList();
        var mine = profile is null || ids.Count == 0
            ? []
            : await db.Orders
                .Where(order => ids.Contains(order.MenuId) && order.CookCustomerId == profile.Id && order.Status != OrderStatus.Cancelled)
                .GroupBy(order => order.MenuId)
                .Select(group => new { MenuId = group.Key, OrderId = group.Min(order => order.Id) })
                .ToDictionaryAsync(row => row.MenuId, row => row.OrderId, cancellationToken);

        return TypedResults.Ok(new CustomerMenuDaysResponse(
            today,
            [.. menus.Select(menu => new CustomerMenuDay(
                menu.Id, menu.Date, menu.Status, menu.DeadlineAt,
                PublishedMenus.AcceptsOrders(menu, now),
                mine.TryGetValue(menu.Id, out var orderId) ? orderId : null))]));
    }

    /// <summary>"Barcha taomlar": the cook's active dishes, read-only (only a menu's dishes can be ordered).</summary>
    private static async Task<Ok<List<CustomerDishResponse>>> DishesAsync(
        PreppaDbContext db, ImageUrls urls, CancellationToken cancellationToken) =>
        TypedResults.Ok(await PublishedMenus.DishesAsync(db, urls, cancellationToken));

    private static async Task<Results<Ok<CustomerMenuResponse>, ProblemHttpResult>> TodayAsync(
        ClaimsPrincipal user, PreppaDbContext db, ImageUrls urls, TimeProvider time, CancellationToken cancellationToken)
    {
        var today = TashkentTime.Today(time.GetUtcNow());
        var id = await db.DailyMenus.Where(menu => menu.Date == today && PublishedMenus.Statuses.Contains(menu.Status))
            .Select(menu => (long?)menu.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (id is null || await LoadAsync(db, id.Value, user, urls, time, cancellationToken) is not { } menu)
        {
            return CookProblems.NotFound("no_menu_today", "No menu today.");
        }

        return TypedResults.Ok(menu);
    }

    private static async Task<Results<Ok<CustomerMenuResponse>, NotFound>> GetAsync(
        long id, ClaimsPrincipal user, PreppaDbContext db, ImageUrls urls, TimeProvider time, CancellationToken cancellationToken) =>
        await LoadAsync(db, id, user, urls, time, cancellationToken) is { } menu ? TypedResults.Ok(menu) : TypedResults.NotFound();

    private static async Task<CustomerMenuResponse?> LoadAsync(
        PreppaDbContext db, long id, ClaimsPrincipal user, ImageUrls urls, TimeProvider time, CancellationToken cancellationToken)
    {
        if (await PublishedMenus.LoadAsync(db, id, urls, time.GetUtcNow(), cancellationToken) is not { } menu)
        {
            return null;
        }

        var profile = await CustomerSession.ProfileAsync(db, user, cancellationToken);
        var myOrderId = profile is null
            ? null
            : await db.Orders.Where(order => order.MenuId == id && order.CookCustomerId == profile.Id && order.Status != OrderStatus.Cancelled)
                .Select(order => (long?)order.Id)
                .FirstOrDefaultAsync(cancellationToken);
        return menu with { MyOrderId = myOrderId };
    }
}
