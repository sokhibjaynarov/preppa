using Microsoft.EntityFrameworkCore;
using Preppa.Api.Cooks;
using Preppa.Domain;
using Preppa.Domain.Menus;
using Preppa.Infrastructure.Images;
using Preppa.Infrastructure.Menus;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Api.Customers;

/// <summary>
/// What a cook shows of their menus and dishes, the same for a customer's Mini App and a visitor of the cook's site: only
/// published menus (drafts, scheduled and cancelled ones are not found), listed rows and dishes that are not archived.
/// Reads under the caller's tenant.
/// </summary>
internal static class PublishedMenus
{
    public static readonly MenuStatus[] Statuses = [MenuStatus.Open, MenuStatus.Closed, MenuStatus.Delivered];

    /// <summary>How many day chips at most: a cook publishes days ahead, rarely more than a week.</summary>
    public const int MaxDays = 14;

    /// <summary>Open and before the deadline, by the server's clock.</summary>
    public static bool AcceptsOrders(DailyMenu menu, DateTimeOffset now) => menu.Status == MenuStatus.Open && now < menu.DeadlineAt;

    /// <summary>
    /// Every published menu from today on (Tashkent), plus an earlier day's still taking orders (its deadline extended past
    /// midnight); by date, at most <see cref="MaxDays"/>.
    /// </summary>
    public static Task<List<DailyMenu>> DaysAsync(PreppaDbContext db, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var today = TashkentTime.Today(now);
        return db.DailyMenus.AsNoTracking()
            .Where(menu => Statuses.Contains(menu.Status) && (menu.Date >= today || (menu.Status == MenuStatus.Open && menu.DeadlineAt > now)))
            .OrderBy(menu => menu.Date).ThenBy(menu => menu.Id)
            .Take(MaxDays)
            .ToListAsync(cancellationToken);
    }

    public static async Task<List<CustomerDishResponse>> DishesAsync(PreppaDbContext db, ImageUrls urls, CancellationToken cancellationToken)
    {
        var dishes = await db.Dishes.AsNoTracking().Where(dish => !dish.Archived)
            .OrderBy(dish => dish.Name).ThenBy(dish => dish.Id)
            .Select(dish => new { dish.Id, dish.Name, dish.Description, dish.Category, dish.PhotoKey, dish.Price })
            .ToListAsync(cancellationToken);

        // By name in the database (its ICU collation), then by category in the menu's order: the column is text, so the
        // database would sort categories alphabetically. OrderBy is stable, names stay sorted inside a category.
        return [.. dishes
            .OrderBy(dish => dish.Category)
            .Select(dish => new CustomerDishResponse(dish.Id, dish.Name, dish.Description, dish.Category, urls.For(dish.PhotoKey), dish.Price))];
    }

    /// <summary>The menu without anybody's order (<see cref="CustomerMenuResponse.MyOrderId"/> is null); null: not published.</summary>
    public static async Task<CustomerMenuResponse?> LoadAsync(
        PreppaDbContext db, long id, ImageUrls urls, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var menu = await db.DailyMenus.AsNoTracking()
            .FirstOrDefaultAsync(row => row.Id == id && Statuses.Contains(row.Status), cancellationToken);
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
        var bonuses = await MenuBonuses.LinksAsync(db, [.. items.Select(row => row.item.Id)], activeOnly: false, cancellationToken);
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

        return new CustomerMenuResponse(
            menu.Id,
            menu.Date,
            menu.DeadlineAt,
            menu.DeliveryFrom,
            menu.DeliveryTo,
            menu.Status,
            AcceptsOrders(menu, now),
            items.Select(row =>
            {
                var state = pool.State(row.item.Id);
                if (row.set is null)
                {
                    return new CustomerMenuItemResponse(
                        row.item.Id, row.dish!.Id, row.dish.Name, row.dish.Description, row.dish.Category, urls.For(row.dish.PhotoKey),
                        row.item.Price, state.Remaining, state.SoldOut, Bonuses: [.. bonuses[row.item.Id].Select(bonus => bonus.Name)]);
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
                    state.Reason,
                    [.. bonuses[row.item.Id].Select(bonus => bonus.Name)]);
            }).ToList(),
            MyOrderId: null,
            menu.SellMode);
    }
}
