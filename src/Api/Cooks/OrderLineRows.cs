using Microsoft.EntityFrameworkCore;
using Preppa.Domain.Orders;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Api.Cooks;

/// <summary>An order line with what it sold: a dish (<see cref="DishId"/>) or (step 17) a set with its composition copy.</summary>
/// <param name="Bonuses">Cook bonuses (2026-12-16): the line's copy (names, in the cook's order); empty without one.</param>
internal sealed record OrderLineRow(
    OrderItem Item, long? DishId, long? SetId, string Name, List<MenuSetComponentResponse>? Components, List<string> Bonuses)
{
    public MenuItemKind Kind => SetId is null ? MenuItemKind.Dish : MenuItemKind.Set;
}

/// <summary>
/// The lines of orders, for every reader of order lines (cook, customer, bot): left joins to the dish and the set, since
/// <c>dish_id</c> is null on a set row and an inner join would silently drop the line. Reads under the caller's filters.
/// </summary>
internal static class OrderLineRows
{
    /// <summary>The lines of <paramref name="orderIds"/>, each order's in menu item order.</summary>
    public static async Task<List<OrderLineRow>> LoadAsync(PreppaDbContext db, IReadOnlyCollection<long> orderIds, CancellationToken cancellationToken)
    {
        var rows = await (
                from item in db.OrderItems.AsNoTracking()
                where orderIds.Contains(item.OrderId)
                join menuItem in db.DailyMenuItems.AsNoTracking() on item.MenuItemId equals menuItem.Id
                join dish in db.Dishes.AsNoTracking() on menuItem.DishId equals (long?)dish.Id into dishes
                from dish in dishes.DefaultIfEmpty()
                join set in db.DishSets.AsNoTracking() on menuItem.SetId equals (long?)set.Id into sets
                from set in sets.DefaultIfEmpty()
                select new { item, menuItem.DishId, menuItem.SetId, Name = dish != null ? dish.Name : set!.Name })
            .ToListAsync(cancellationToken);
        var components = await CookMenuEndpoints.ComponentsAsync(
            db, [.. rows.Where(row => row.SetId is not null).Select(row => row.item.MenuItemId).Distinct()], cancellationToken);
        var lineIds = rows.Select(row => row.item.Id).ToList();
        var bonuses = (await db.OrderItemBonuses.AsNoTracking().Where(copy => lineIds.Contains(copy.OrderItemId))
                .OrderBy(copy => copy.OrderItemId).ThenBy(copy => copy.Position)
                .Select(copy => new { copy.OrderItemId, copy.Name })
                .ToListAsync(cancellationToken))
            .ToLookup(copy => copy.OrderItemId, copy => copy.Name);
        return [.. rows
            .OrderBy(row => row.item.OrderId).ThenBy(row => row.item.MenuItemId)
            .Select(row => new OrderLineRow(
                row.item, row.DishId, row.SetId, row.Name, row.SetId is null ? null : [.. components[row.item.MenuItemId]], [.. bonuses[row.item.Id]]))];
    }
}
