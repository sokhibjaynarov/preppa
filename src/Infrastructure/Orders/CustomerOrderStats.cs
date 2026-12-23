using Microsoft.EntityFrameworkCore;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Infrastructure.Orders;

/// <summary>
/// How much a customer orders at one cook (the "Mijozlar" list and card): the orders that were not cancelled and the
/// menu date of the latest one. Reads run on the cook's tenant-scoped context, so only the cook's own orders count.
/// </summary>
/// <param name="OrderCount">Orders not cancelled (an order on a menu that is still open counts).</param>
/// <param name="LastOrderDate">The menu date of the latest of them; null when there is none.</param>
/// <param name="WaitingCount">
/// Of them on a menu that is still open: charged only when it closes, so until then the customer has not paid for them and
/// owes nothing for them either.
/// </param>
public sealed record CustomerOrderStats(int OrderCount, DateOnly? LastOrderDate, int WaitingCount)
{
    public static readonly CustomerOrderStats None = new(0, null, 0);

    /// <summary>One customer (the card).</summary>
    public static async Task<CustomerOrderStats> ComputeAsync(PreppaDbContext db, long cookCustomerId, CancellationToken cancellationToken)
    {
        var menus = await db.Orders
            .Where(order => order.CookCustomerId == cookCustomerId && order.Status != OrderStatus.Cancelled)
            .Join(db.DailyMenus, order => order.MenuId, menu => menu.Id, (order, menu) => new { menu.Date, menu.Status })
            .ToListAsync(cancellationToken);
        return menus.Count == 0 ? None : new(menus.Count, menus.Max(menu => menu.Date), menus.Count(menu => menu.Status == MenuStatus.Open));
    }

    /// <summary>Every customer of the context's cook at once, in one grouped query. Customers with no order are left out: use <c>GetValueOrDefault(id, None)</c>.</summary>
    public static async Task<IReadOnlyDictionary<long, CustomerOrderStats>> ComputeManyAsync(
        PreppaDbContext db, CancellationToken cancellationToken) =>
        await db.Orders
            .Where(order => order.Status != OrderStatus.Cancelled)
            .Join(db.DailyMenus, order => order.MenuId, menu => menu.Id, (order, menu) => new { order.CookCustomerId, menu.Date, menu.Status })
            .GroupBy(row => row.CookCustomerId)
            .Select(group => new
            {
                CookCustomerId = group.Key,
                Count = group.Count(),
                Last = group.Max(row => row.Date),
                Waiting = group.Count(row => row.Status == MenuStatus.Open),
            })
            .ToDictionaryAsync(row => row.CookCustomerId, row => new CustomerOrderStats(row.Count, row.Last, row.Waiting), cancellationToken);
}
