using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Auth;
using Oshpazim.Api.Cooks;
using Oshpazim.Domain;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Orders;
using Oshpazim.Infrastructure.Images;
using Oshpazim.Infrastructure.Menus;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Api.Customers;

/// <summary>
/// "Bugungi menyu" (SPEC "Mijoz Mini App'i" 1): a published menu (open, closed or delivered; drafts, scheduled and
/// cancelled menus are not found), its dishes with portions left, the bonus progress of the customer's own address and
/// the customer's own live order. Readable without a profile: onboarding starts only when the customer orders.
/// </summary>
public static class CustomerMenuEndpoints
{
    private static readonly MenuStatus[] Published = [MenuStatus.Open, MenuStatus.Closed, MenuStatus.Delivered];

    public static IEndpointRouteBuilder MapCustomerMenuEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/customer/menus").RequireCustomerTenant();
        group.MapGet("today", TodayAsync);
        group.MapGet("available", AvailableAsync);
        group.MapGet("{id:long}", GetAsync);
        endpoints.MapGroup("/api/customer").RequireCustomerTenant().MapGet("dishes", DishesAsync);
        return endpoints;
    }

    /// <summary>How many day chips at most: a cook publishes days ahead, rarely more than a week.</summary>
    internal const int MaxDays = 14;

    /// <summary>
    /// The day chips: every published menu from today on (Tashkent, by the server's clock), a later day's as soon as the
    /// cook publishes it, plus an earlier day's menu still taking orders (its deadline extended past midnight).
    /// </summary>
    private static async Task<Ok<CustomerMenuDaysResponse>> AvailableAsync(
        ClaimsPrincipal user, OshpazimDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var today = TashkentTime.Today(now);
        var menus = await db.DailyMenus.AsNoTracking()
            .Where(menu => Published.Contains(menu.Status) && (menu.Date >= today || (menu.Status == MenuStatus.Open && menu.DeadlineAt > now)))
            .OrderBy(menu => menu.Date).ThenBy(menu => menu.Id)
            .Take(MaxDays)
            .Select(menu => new { menu.Id, menu.Date, menu.Status, menu.DeadlineAt })
            .ToListAsync(cancellationToken);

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
                AcceptingOrders: menu.Status == MenuStatus.Open && now < menu.DeadlineAt,
                mine.TryGetValue(menu.Id, out var orderId) ? orderId : null))]));
    }

    /// <summary>"Barcha taomlar": the cook's active dishes, read-only (only a menu's dishes can be ordered).</summary>
    private static async Task<Ok<List<CustomerDishResponse>>> DishesAsync(
        OshpazimDbContext db, ImageUrls urls, CancellationToken cancellationToken)
    {
        var dishes = await db.Dishes.AsNoTracking().Where(dish => !dish.Archived)
            .OrderBy(dish => dish.Name).ThenBy(dish => dish.Id)
            .Select(dish => new { dish.Id, dish.Name, dish.Description, dish.Category, dish.PhotoKey, dish.Price })
            .ToListAsync(cancellationToken);

        // By name in the database (its ICU collation), then by category in the menu's order: the column is text, so the
        // database would sort categories alphabetically. OrderBy is stable, names stay sorted inside a category.
        return TypedResults.Ok(dishes
            .OrderBy(dish => dish.Category)
            .Select(dish => new CustomerDishResponse(dish.Id, dish.Name, dish.Description, dish.Category, urls.For(dish.PhotoKey), dish.Price))
            .ToList());
    }

    private static async Task<Results<Ok<CustomerMenuResponse>, ProblemHttpResult>> TodayAsync(
        ClaimsPrincipal user, OshpazimDbContext db, ImageUrls urls, TimeProvider time, CancellationToken cancellationToken)
    {
        var today = TashkentTime.Today(time.GetUtcNow());
        var id = await db.DailyMenus.Where(menu => menu.Date == today && Published.Contains(menu.Status))
            .Select(menu => (long?)menu.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (id is null || await LoadAsync(db, id.Value, user, urls, time, cancellationToken) is not { } menu)
        {
            return CookProblems.NotFound("no_menu_today", "No menu today.");
        }

        return TypedResults.Ok(menu);
    }

    private static async Task<Results<Ok<CustomerMenuResponse>, NotFound>> GetAsync(
        long id, ClaimsPrincipal user, OshpazimDbContext db, ImageUrls urls, TimeProvider time, CancellationToken cancellationToken) =>
        await LoadAsync(db, id, user, urls, time, cancellationToken) is { } menu ? TypedResults.Ok(menu) : TypedResults.NotFound();

    internal static async Task<CustomerMenuResponse?> LoadAsync(
        OshpazimDbContext db, long id, ClaimsPrincipal user, ImageUrls urls, TimeProvider time, CancellationToken cancellationToken)
    {
        var menu = await db.DailyMenus.AsNoTracking()
            .FirstOrDefaultAsync(row => row.Id == id && Published.Contains(row.Status), cancellationToken);
        if (menu is null)
        {
            return null;
        }

        // Step 17: listed rows only (a hidden set component is not for sale alone); sets first, then dishes by category.
        var items = (await (
                from item in db.DailyMenuItems.AsNoTracking()
                where item.MenuId == id && item.Listed
                join dish in db.Dishes.AsNoTracking() on item.DishId equals (long?)dish.Id into dishes
                from dish in dishes.DefaultIfEmpty()
                join set in db.DishSets.AsNoTracking() on item.SetId equals (long?)set.Id into sets
                from set in sets.DefaultIfEmpty()
                select new { item, dish, set })
            .ToListAsync(cancellationToken))
            .OrderBy(row => row.set is null ? 1 : 0).ThenBy(row => row.dish?.Category).ThenBy(row => row.item.Id)
            .ToList();
        var pool = await MenuPool.LoadAsync(db, id, cancellationToken);
        var setRowIds = items.Where(row => row.set is not null).Select(row => row.item.Id).ToList();
        var components = (await db.DailyMenuSetItems.AsNoTracking().Where(component => setRowIds.Contains(component.MenuItemId))
                .Join(db.Dishes.AsNoTracking(), component => component.DishId, dish => dish.Id, (component, dish) => new
                {
                    component.Id, component.MenuItemId, component.DishId, dish.Name, dish.Category, component.Qty, dish.PhotoKey,
                })
                .ToListAsync(cancellationToken))
            .OrderBy(component => component.Id)
            .ToLookup(component => component.MenuItemId);
        var dishPrices = setRowIds.Count == 0
            ? []
            : await db.DailyMenuItems.AsNoTracking().Where(item => item.MenuId == id && item.DishId != null)
                .ToDictionaryAsync(item => item.DishId!.Value, item => item.Price, cancellationToken);

        var profile = await CustomerSession.ProfileAsync(db, user, cancellationToken);
        var myOrderId = profile is null
            ? null
            : await db.Orders.Where(order => order.MenuId == id && order.CookCustomerId == profile.Id && order.Status != OrderStatus.Cancelled)
                .Select(order => (long?)order.Id)
                .FirstOrDefaultAsync(cancellationToken);

        return new CustomerMenuResponse(
            menu.Id,
            menu.Date,
            menu.DeadlineAt,
            menu.DeliveryFrom,
            menu.DeliveryTo,
            menu.Status,
            AcceptingOrders: menu.Status == MenuStatus.Open && time.GetUtcNow() < menu.DeadlineAt,
            items.Select(row =>
            {
                var state = pool.State(row.item.Id);
                if (row.set is null)
                {
                    return new CustomerMenuItemResponse(
                        row.item.Id, row.dish!.Id, row.dish.Name, row.dish.Description, row.dish.Category, urls.For(row.dish.PhotoKey),
                        row.item.Price, state.Remaining, state.SoldOut);
                }

                var parts = components[row.item.Id].ToList();
                var separate = parts.Sum(part => part.Qty * dishPrices.GetValueOrDefault(part.DishId));
                return new CustomerMenuItemResponse(
                    row.item.Id, null, row.set.Name, row.set.Description, null, urls.For(row.set.PhotoKey),
                    row.item.Price, state.Remaining, state.SoldOut,
                    MenuItemKind.Set,
                    row.set.Id,
                    [.. parts.Select(part => new CustomerSetComponent(part.DishId, part.Name, part.Category, part.Qty, urls.For(part.PhotoKey)))],
                    separate,
                    separate > row.item.Price ? separate - row.item.Price : null,
                    state.Reason);
            }).ToList(),
            profile?.DefaultAddressId is long addressId ? await ProgressAsync(db, id, addressId, cancellationToken) : null,
            myOrderId,
            menu.SellMode);
    }

    /// <summary>
    /// The customer's own address only (never another address's name or count). The count is every customer's live
    /// orders at that address: an aggregate, so it alone bypasses the customer filter and returns no rows.
    /// </summary>
    private static async Task<CustomerAddressProgress?> ProgressAsync(
        OshpazimDbContext db, long menuId, long addressId, CancellationToken cancellationToken)
    {
        // Shared only: a personal address has no bonuses (SPEC "Bonuslar").
        var address = await db.Addresses.AsNoTracking().Where(row => row.Id == addressId && row.Active && row.Kind == AddressKind.Shared)
            .Select(row => new { row.Name, row.Floor })
            .FirstOrDefaultAsync(cancellationToken);
        if (address is null)
        {
            return null;
        }

        var orders = await db.Orders.IgnoreQueryFilters([CustomerFilter.Name])
            .CountAsync(order => order.MenuId == menuId && order.AddressId == addressId && order.Status != OrderStatus.Cancelled, cancellationToken);
        var rules = await db.BonusRules.AsNoTracking()
            .Where(rule => rule.Active && (rule.AddressId == null || rule.AddressId == addressId))
            .ToListAsync(cancellationToken);
        return new CustomerAddressProgress(addressId, address.Name, address.Floor, orders, AddressBonusProgress.For(rules, addressId, orders));
    }
}
