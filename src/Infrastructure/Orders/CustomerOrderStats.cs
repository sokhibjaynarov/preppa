using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Orders;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Infrastructure.Orders;

/// <summary>
/// How much a customer orders at one cook (the "Mijozlar" list and card): the orders that were not cancelled and the
/// menu date of the latest one. Reads run on the cook's tenant-scoped context, so only the cook's own orders count.
/// </summary>
/// <param name="OrderCount">Orders not cancelled (an order on a menu that is still open counts).</param>
/// <param name="LastOrderDate">The menu date of the latest of them; null when there is none.</param>
public sealed record CustomerOrderStats(int OrderCount, DateOnly? LastOrderDate)
{
    public static readonly CustomerOrderStats None = new(0, null);

    /// <summary>One customer (the card).</summary>
    public static async Task<CustomerOrderStats> ComputeAsync(OshpazimDbContext db, long cookCustomerId, CancellationToken cancellationToken)
    {
        var dates = await db.Orders
            .Where(order => order.CookCustomerId == cookCustomerId && order.Status != OrderStatus.Cancelled)
            .Join(db.DailyMenus, order => order.MenuId, menu => menu.Id, (order, menu) => menu.Date)
            .ToListAsync(cancellationToken);
        return dates.Count == 0 ? None : new(dates.Count, dates.Max());
    }

    /// <summary>Every customer of the context's cook at once, in one grouped query. Customers with no order are left out: use <c>GetValueOrDefault(id, None)</c>.</summary>
    public static async Task<IReadOnlyDictionary<long, CustomerOrderStats>> ComputeManyAsync(
        OshpazimDbContext db, CancellationToken cancellationToken) =>
        await db.Orders
            .Where(order => order.Status != OrderStatus.Cancelled)
            .Join(db.DailyMenus, order => order.MenuId, menu => menu.Id, (order, menu) => new { order.CookCustomerId, menu.Date })
            .GroupBy(row => row.CookCustomerId)
            .Select(group => new { CookCustomerId = group.Key, Count = group.Count(), Last = group.Max(row => row.Date) })
            .ToDictionaryAsync(row => row.CookCustomerId, row => new CustomerOrderStats(row.Count, row.Last), cancellationToken);
}
