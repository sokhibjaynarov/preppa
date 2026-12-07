using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Menus;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Infrastructure.Menus;

/// <summary>A menu's rows and composition as <see cref="PortionPool"/> reads them (step 17).</summary>
public sealed record MenuPoolSnapshot(IReadOnlyList<PoolRow> Rows, MenuComposition Composition)
{
    public PoolState State(long rowId) => PortionPool.State(rowId, Rows, Composition);
}

public static class MenuPool
{
    /// <summary>
    /// The composition of a menu (set rows' copies and each dish's row). Reads under the caller's tenant filter;
    /// <paramref name="ignoreTenant"/> for jobs that already scope by menu id.
    /// </summary>
    public static async Task<MenuComposition> CompositionAsync(
        OshpazimDbContext db, long menuId, CancellationToken cancellationToken, bool ignoreTenant = false)
    {
        var items = ignoreTenant ? db.DailyMenuItems.IgnoreQueryFilters() : db.DailyMenuItems;
        var components = ignoreTenant ? db.DailyMenuSetItems.IgnoreQueryFilters() : db.DailyMenuSetItems;
        var dishRows = await items.AsNoTracking().Where(item => item.MenuId == menuId && item.DishId != null)
            .Select(item => new { item.Id, DishId = item.DishId!.Value }).ToListAsync(cancellationToken);
        var rowIds = items.Where(item => item.MenuId == menuId).Select(item => item.Id);
        var setRows = await components.AsNoTracking().Where(component => rowIds.Contains(component.MenuItemId))
            .OrderBy(component => component.Id)
            .Select(component => new { component.MenuItemId, component.DishId, component.Qty }).ToListAsync(cancellationToken);
        return new MenuComposition(
            setRows.GroupBy(row => row.MenuItemId).ToDictionary(
                group => group.Key, group => (IReadOnlyList<SetComponent>)group.Select(row => new SetComponent(row.DishId, row.Qty)).ToList()),
            dishRows.ToDictionary(row => row.DishId, row => row.Id));
    }

    /// <summary>Every row of the menu with its name (dish or set), and the composition.</summary>
    public static async Task<MenuPoolSnapshot> LoadAsync(OshpazimDbContext db, long menuId, CancellationToken cancellationToken, bool ignoreTenant = false)
    {
        var items = ignoreTenant ? db.DailyMenuItems.IgnoreQueryFilters() : db.DailyMenuItems;
        var dishes = ignoreTenant ? db.Dishes.IgnoreQueryFilters() : db.Dishes;
        var sets = ignoreTenant ? db.DishSets.IgnoreQueryFilters() : db.DishSets;
        var rows = await (
            from item in items.AsNoTracking()
            where item.MenuId == menuId
            join dish in dishes.AsNoTracking() on item.DishId equals (long?)dish.Id into dishMatch
            from dish in dishMatch.DefaultIfEmpty()
            join set in sets.AsNoTracking() on item.SetId equals (long?)set.Id into setMatch
            from set in setMatch.DefaultIfEmpty()
            select new PoolRow(item.Id, item.DishId, item.SetId, item.PortionLimit, item.SoldCount, item.SoldOut, dish != null ? dish.Name : set!.Name))
            .ToListAsync(cancellationToken);
        return new MenuPoolSnapshot(rows, await CompositionAsync(db, menuId, cancellationToken, ignoreTenant));
    }
}
