namespace Oshpazim.Domain.Menus;

/// <summary>One dish of a set row's composition copy on a menu: its count in one set.</summary>
public sealed record SetComponent(long DishId, int Qty);

/// <summary>
/// A menu's composition: each set row's components, and the row of each dish on the menu (listed or hidden; every
/// component has one).
/// </summary>
public sealed record MenuComposition(IReadOnlyDictionary<long, IReadOnlyList<SetComponent>> SetRows, IReadOnlyDictionary<long, long> DishRows)
{
    public static readonly MenuComposition Empty = new(new Dictionary<long, IReadOnlyList<SetComponent>>(), new Dictionary<long, long>());
}

/// <summary>A menu row as the pool reads it. <paramref name="Name"/> is the dish's (or set's) name, for the sold-out reason.</summary>
public sealed record PoolRow(long Id, long? DishId, long? SetId, int? Limit, int Sold, bool SoldOut, string Name);

/// <param name="Remaining">Portions a customer can still take; null when nothing limits it.</param>
/// <param name="Reason">A set's sold-out reason: <see cref="PortionPool.SetReason"/> or the name of the component that ran out.</param>
public sealed record PoolState(int? Remaining, bool SoldOut, string? Reason);

/// <summary>
/// The shared portion pool of step 17 (SPEC "Setlar" → "Porsiya hisobi"), pure logic. A set line takes its own row and
/// each component's row (qty × the dish's count in the set), whether that dish is listed or hidden; all changes of one
/// order change are summed per row and taken in row id order, one atomic UPDATE each, as before.
/// </summary>
public static class PortionPool
{
    /// <summary>The reason when the set row itself is sold out (marked, or its own limit reached).</summary>
    public const string SetReason = "set";

    /// <summary>The per-row deltas of order lines (positive takes, negative releases), merged, in id order, zeros dropped.</summary>
    public static List<(long MenuItemId, int Qty)> Expand(IEnumerable<(long MenuItemId, int Qty)> lines, MenuComposition menu)
    {
        var sums = new SortedDictionary<long, int>();
        foreach (var (menuItemId, qty) in lines)
        {
            foreach (var (rowId, rowQty) in Parts(menuItemId, qty, menu))
            {
                sums[rowId] = sums.GetValueOrDefault(rowId) + rowQty;
            }
        }

        return sums.Where(pair => pair.Value != 0).Select(pair => (pair.Key, pair.Value)).ToList();
    }

    /// <summary>The order lines (menu item ids, in line order) that take portions from <paramref name="rowId"/>.</summary>
    public static List<long> LinesTaking(long rowId, IEnumerable<(long MenuItemId, int Qty)> lines, MenuComposition menu) =>
        lines.Where(line => Parts(line.MenuItemId, 1, menu).Any(part => part.RowId == rowId)).Select(line => line.MenuItemId).Distinct().ToList();

    /// <summary>
    /// Remaining and sold-out of a row. A dish: its limit − sold, sold out at 0 or when marked. A set: the least of its own
    /// remaining and ⌊component remaining / count⌋ for each component; sold out when marked, at 0, or when a component is
    /// marked or has fewer portions than one set needs (the reason names that dish; the first one in composition order).
    /// </summary>
    public static PoolState State(long rowId, IReadOnlyCollection<PoolRow> rows, MenuComposition menu)
    {
        var byId = rows.ToDictionary(row => row.Id);
        var row = byId[rowId];
        var own = row.Limit is int limit ? Math.Max(0, limit - row.Sold) : (int?)null;
        if (!menu.SetRows.TryGetValue(rowId, out var components))
        {
            var dishSoldOut = row.SoldOut || own == 0;
            return new PoolState(dishSoldOut ? 0 : own, dishSoldOut, null);
        }

        if (row.SoldOut || own == 0)
        {
            return new PoolState(0, true, SetReason);
        }

        var remaining = own;
        foreach (var component in components)
        {
            var dish = byId[menu.DishRows[component.DishId]];
            var pool = dish.Limit is int dishLimit ? Math.Max(0, dishLimit - dish.Sold) / component.Qty : (int?)null;
            if (dish.SoldOut || pool == 0)
            {
                return new PoolState(0, true, dish.Name);
            }

            if (pool is int sets && (remaining is null || sets < remaining))
            {
                remaining = sets;
            }
        }

        return new PoolState(remaining, false, null);
    }

    private static IEnumerable<(long RowId, int Qty)> Parts(long menuItemId, int qty, MenuComposition menu)
    {
        yield return (menuItemId, qty);
        if (menu.SetRows.TryGetValue(menuItemId, out var components))
        {
            foreach (var component in components)
            {
                yield return (menu.DishRows[component.DishId], qty * component.Qty);
            }
        }
    }
}
