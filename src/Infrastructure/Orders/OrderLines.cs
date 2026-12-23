using Microsoft.EntityFrameworkCore;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;
using Preppa.Infrastructure.Menus;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Infrastructure.Orders;

/// <summary>
/// What is ordered, for a new order, a change and a cancel: today's prices, the order's amounts, its lines with their
/// bonuses, and the menu's portions.
/// </summary>
internal static class OrderLines
{
    /// <summary>
    /// Today's price of every line's menu item, or null if any line is not on this menu. A hidden set component
    /// (<c>listed = false</c>, step 17) is not for sale alone.
    /// </summary>
    public static async Task<Dictionary<long, long>?> MenuPricesAsync(
        PreppaDbContext db, long menuId, IReadOnlyList<OrderLine> lines, CancellationToken cancellationToken)
    {
        var ids = lines.Select(line => line.MenuItemId).ToList();
        var prices = await db.DailyMenuItems.AsNoTracking()
            .Where(item => item.MenuId == menuId && item.Listed && ids.Contains(item.Id))
            .ToDictionaryAsync(item => item.Id, item => item.Price, cancellationToken);
        return prices.Count == ids.Count ? prices : null;
    }

    public static void SetAmounts(Order order, IReadOnlyList<OrderLine> lines, Dictionary<long, long> prices, long deliveryFee)
    {
        order.Subtotal = lines.Sum(line => line.Qty * prices[line.MenuItemId]);
        order.DeliveryFee = deliveryFee;
        order.Discount = 0; // kept for old orders' history (the address bonuses were removed in 19-qadam)
        order.Total = order.Subtotal + order.DeliveryFee - order.Discount;
    }

    /// <summary>
    /// After the close (step 10): new lines, but the delivery fee stays (frozen, 19-qadam) and an old order's discount
    /// is capped so the total never goes below zero. Never use <see cref="SetAmounts"/> here: it zeroes the discount.
    /// </summary>
    public static void SetAmountsAfterClose(Order order, IReadOnlyList<OrderLine> lines, Dictionary<long, long> prices)
    {
        order.Subtotal = lines.Sum(line => line.Qty * prices[line.MenuItemId]);
        order.Discount = Math.Min(order.Discount, order.Subtotal + order.DeliveryFee);
        order.Total = order.Subtotal + order.DeliveryFee - order.Discount;
    }

    /// <summary>
    /// Writes the order's lines and (cook bonuses, SPEC 2026-12-16 §1.14) each line's copy of its menu row's bonuses, by
    /// name, in the cook's order. A line whose menu row was on the order before keeps its earlier copy
    /// (<paramref name="kept"/>); a new line takes the menu row's bonuses as they are now. The lines are saved (their
    /// ids are needed); the copies are added for the caller's next save.
    /// </summary>
    public static async Task AddLinesAsync(
        PreppaDbContext db,
        Order order,
        IReadOnlyList<OrderLine> lines,
        Dictionary<long, long> prices,
        IReadOnlyDictionary<long, List<OrderItemBonus>>? kept,
        CancellationToken cancellationToken)
    {
        var items = NewItems(order, lines, prices).ToList();
        db.OrderItems.AddRange(items);
        await db.SaveChangesAsync(cancellationToken);

        var fresh = items.Select(item => item.MenuItemId).Where(id => kept is null || !kept.ContainsKey(id)).Distinct().ToList();
        var current = fresh.Count == 0
            ? []
            : (await db.MenuItemBonuses.AsNoTracking()
                .Where(link => fresh.Contains(link.MenuItemId))
                .Join(db.BonusItems.AsNoTracking(), link => link.BonusItemId, bonus => bonus.Id, (link, bonus) => new
                {
                    link.MenuItemId, link.BonusItemId, bonus.Name, link.Position,
                })
                .ToListAsync(cancellationToken))
            .Select(row => (row.MenuItemId, Copy: new OrderItemBonus { Name = row.Name, BonusItemId = row.BonusItemId, Position = row.Position }))
            .ToList();
        foreach (var item in items)
        {
            var copies = kept is not null && kept.TryGetValue(item.MenuItemId, out var earlier)
                ? earlier
                : current.Where(row => row.MenuItemId == item.MenuItemId).Select(row => row.Copy).ToList();
            db.OrderItemBonuses.AddRange(copies.OrderBy(copy => copy.Position).Select(copy => new OrderItemBonus
            {
                CookId = order.CookId,
                OrderItemId = item.Id,
                BonusItemId = copy.BonusItemId,
                Name = copy.Name,
                Position = copy.Position,
            }));
        }
    }

    /// <summary>
    /// Removes an order's lines (a change rewrites them) and their bonus copies first (foreign keys are Restrict); returns
    /// each removed line's copy by menu row, so a line that stays keeps it (an empty list: it had none).
    /// </summary>
    public static async Task<Dictionary<long, List<OrderItemBonus>>> RemoveLinesAsync(PreppaDbContext db, List<OrderItem> oldItems, CancellationToken cancellationToken)
    {
        var ids = oldItems.Select(item => item.Id).ToList();
        var copies = await db.OrderItemBonuses.AsNoTracking().Where(copy => ids.Contains(copy.OrderItemId)).ToListAsync(cancellationToken);
        var kept = oldItems.GroupBy(item => item.MenuItemId).ToDictionary(
            group => group.Key,
            group => copies.Where(copy => group.Any(item => item.Id == copy.OrderItemId)).ToList());
        if (copies.Count > 0)
        {
            await db.OrderItemBonuses.Where(copy => ids.Contains(copy.OrderItemId)).ExecuteDeleteAsync(cancellationToken);
        }

        db.OrderItems.RemoveRange(oldItems);
        return kept;
    }

    private static IEnumerable<OrderItem> NewItems(Order order, IReadOnlyList<OrderLine> lines, Dictionary<long, long> prices) =>
        lines.Select(line => new OrderItem
        {
            CookId = order.CookId,
            OrderId = order.Id,
            MenuItemId = line.MenuItemId,
            Qty = line.Qty,
            UnitPrice = prices[line.MenuItemId],
            LineTotal = line.Qty * prices[line.MenuItemId],
        });

    /// <summary>
    /// The refusal for rows that ran out: each order line taking one of them, in request order, with its reason (a set's
    /// own row: "set"; else the first of its dishes, in composition order, that ran out).
    /// </summary>
    public static async Task<OrderResult> SoldOutAsync(
        PreppaDbContext db, long menuId, IReadOnlyCollection<long> rows, IReadOnlyList<OrderLine> lines, CancellationToken cancellationToken)
    {
        var pool = await MenuPool.LoadAsync(db, menuId, cancellationToken, ignoreTenant: true);
        var names = pool.Rows.ToDictionary(row => row.Id, row => row.Name);
        var refused = new List<SoldOutLine>();
        foreach (var line in lines)
        {
            var isSet = pool.Composition.SetRows.TryGetValue(line.MenuItemId, out var components);
            if (rows.Contains(line.MenuItemId))
            {
                refused.Add(new SoldOutLine(line.MenuItemId, isSet ? PortionPool.SetReason : null));
            }
            else if (isSet && components!.Select(component => (long?)pool.Composition.DishRows[component.DishId]).FirstOrDefault(row => rows.Contains(row!.Value)) is long row)
            {
                refused.Add(new SoldOutLine(line.MenuItemId, names[row]));
            }
        }

        return new OrderResult { Error = OrderError.SoldOut, SoldOutMenuItemIds = [.. refused.Select(line => line.MenuItemId)], SoldOutLines = refused };
    }

    /// <summary>
    /// Moves <c>sold_count</c> by each line delta, expanded through the shared pool (step 17: a set line also moves each
    /// component's row, qty × the dish's count in the set; all deltas summed per row), in menu item order: a positive
    /// delta is taken only if the row is not marked sold out and stays within its limit (one atomic UPDATE); a negative
    /// one is released. Returns the rows whose portions did not fit; the caller then rolls the transaction back. Raw SQL
    /// adds cook_id itself. The composition is read by menu id (already this cook's, locked by the caller).
    /// </summary>
    public static async Task<List<long>> TakePortionsAsync(
        PreppaDbContext db, long menuId, IEnumerable<(long MenuItemId, int Qty)> lineDeltas, long cookId, CancellationToken cancellationToken)
    {
        var composition = await MenuPool.CompositionAsync(db, menuId, cancellationToken, ignoreTenant: true);
        var soldOut = new List<long>();
        foreach (var (menuItemId, qty) in PortionPool.Expand(lineDeltas, composition))
        {
            if (qty > 0)
            {
                var taken = await db.Database.ExecuteSqlAsync(
                    $"""
                    UPDATE daily_menu_items SET sold_count = sold_count + {qty}
                    WHERE id = {menuItemId} AND cook_id = {cookId} AND menu_id = {menuId} AND NOT sold_out
                      AND (portion_limit IS NULL OR sold_count + {qty} <= portion_limit)
                    """,
                    cancellationToken);
                if (taken == 0)
                {
                    soldOut.Add(menuItemId);
                }
            }
            else if (qty < 0)
            {
                var released = await db.Database.ExecuteSqlAsync(
                    $"""
                    UPDATE daily_menu_items SET sold_count = sold_count - {-qty}
                    WHERE id = {menuItemId} AND cook_id = {cookId} AND menu_id = {menuId} AND sold_count >= {-qty}
                    """,
                    cancellationToken);
                if (released == 0)
                {
                    throw new InvalidOperationException($"Menu item {menuItemId} has fewer sold portions than its orders hold.");
                }
            }
        }

        return soldOut;
    }
}
