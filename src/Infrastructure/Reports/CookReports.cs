using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain;
using Oshpazim.Domain.Analytics;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Orders;
using Oshpazim.Infrastructure.Orders;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Infrastructure.Reports;

/// <summary>
/// One period of the cook's report. <see cref="Sales"/> and <see cref="Orders"/> are the admin dashboard's GMV and
/// orders (v_cook_daily_stats, by menu date). <see cref="Received"/> is the payments written that Tashkent day,
/// <see cref="Refunded"/> what went back to customers that day; <see cref="Net"/> ("Tushum") is the money kept.
/// </summary>
public sealed record ReportBucket(DateOnly Start, DateOnly End, long Orders, long Sales, long Received, long Refunded)
{
    public long Net => Received - Refunded;
}

/// <param name="Total">Line totals of the dish (before the order's discount, without delivery).</param>
/// <summary>One ranked row: a dish sold alone (<paramref name="DishId"/>), or a set (step 17: <paramref name="IsSet"/>, <paramref name="SetId"/>).</summary>
public sealed record ReportDish(long? DishId, string Name, long Qty, long Total, long? SetId = null, bool IsSet = false);

/// <summary>A shared address of the cook, or (<paramref name="Personal"/>) every personal address in one row, unnamed.</summary>
/// <summary>One row of the address report; <paramref name="Pickup"/> is the row of pickup orders (no address, 19-qadam).</summary>
public sealed record ReportAddress(long? AddressId, string? Name, bool Personal, long Orders, long Total, bool Pickup = false);

/// <summary>What customers owe now: <see cref="CustomerDebt"/> summed, the customer list's numbers.</summary>
public sealed record ReportUnpaid(long Total, long LedgerDebt, int Customers);

public sealed record CookReport(
    ReportGranularity Granularity,
    DateOnly Today,
    IReadOnlyList<ReportBucket> Buckets,
    ReportBucket Selected,
    long AverageCheck,
    IReadOnlyList<ReportDish> Dishes,
    IReadOnlyList<ReportAddress> Addresses,
    ReportUnpaid Unpaid);

/// <summary>
/// The cook's reports (SPEC "Oshpaz paneli" 9, step 12). Read through the context's tenant filter only, never raw SQL,
/// so another cook's rows cannot get in. Sales come from the admin's own view; money from the ledger's payment and
/// refund entries (charges and adjustments are debt, not money); unpaid from <see cref="CustomerDebt"/>.
/// </summary>
public sealed class CookReports(OshpazimDbContext db)
{
    /// <summary>Dishes listed for a period (plan decision 4).</summary>
    public const int TopDishes = 10;

    public async Task<CookReport> BuildAsync(
        ReportGranularity granularity, DateOnly today, ReportRange selected, CancellationToken cancellationToken)
    {
        var window = ReportPeriods.Window(granularity, today);
        var buckets = await BucketsAsync(window, cancellationToken);
        var chosen = buckets.FirstOrDefault(bucket => bucket.Start == selected.Start && bucket.End == selected.End)
            ?? throw new ArgumentOutOfRangeException(nameof(selected), "The selected period is not in the report window.");
        return new CookReport(
            granularity,
            today,
            buckets,
            chosen,
            ReportPeriods.AverageCheck(chosen.Sales, chosen.Orders),
            await DishesAsync(selected, TopDishes, cancellationToken),
            await AddressesAsync(selected, cancellationToken),
            await UnpaidAsync(cancellationToken));
    }

    /// <summary>Sales, orders and money for each of the consecutive <paramref name="ranges"/>.</summary>
    public async Task<List<ReportBucket>> BucketsAsync(IReadOnlyList<ReportRange> ranges, CancellationToken cancellationToken)
    {
        var from = ranges[0].Start;
        var to = ranges[^1].End;
        var days = await db.CookDailyStats.AsNoTracking()
            .Where(stat => stat.Date >= from && stat.Date <= to)
            .Select(stat => new { stat.Date, stat.Orders, stat.Gmv })
            .ToListAsync(cancellationToken);

        // Money by the Tashkent day its ledger entry was written: payments in, refunds (negative amounts) out.
        var (fromInstant, toInstant) = ReportPeriods.Instants(new ReportRange(from, to));
        var money = await db.LedgerEntries.AsNoTracking()
            .Where(entry => (entry.Type == LedgerEntryType.Payment || entry.Type == LedgerEntryType.Refund)
                && entry.CreatedAt >= fromInstant && entry.CreatedAt < toInstant)
            .Select(entry => new { entry.CreatedAt, entry.Type, entry.Amount })
            .ToListAsync(cancellationToken);
        var moneyDays = money.Select(entry => new
        {
            Date = TashkentTime.Today(entry.CreatedAt),
            Received = entry.Type == LedgerEntryType.Payment ? entry.Amount : 0,
            Refunded = entry.Type == LedgerEntryType.Refund ? -entry.Amount : 0,
        }).ToList();

        return ranges.Select(range =>
        {
            var inRange = days.Where(day => range.Contains(day.Date)).ToList();
            var paid = moneyDays.Where(day => range.Contains(day.Date)).ToList();
            return new ReportBucket(
                range.Start,
                range.End,
                inRange.Sum(day => day.Orders),
                checked(inRange.Sum(day => day.Gmv)),
                checked(paid.Sum(day => day.Received)),
                checked(paid.Sum(day => day.Refunded)));
        }).ToList();
    }

    /// <summary>
    /// Dishes and sets of the orders on <paramref name="range"/>'s menu dates (cancelled orders left out, like the sales),
    /// most portions first; their totals add up to the orders' subtotals. A set is one row by its set id; a dish row is what
    /// was sold alone (a set's components are not added to it; hidden component rows take no order lines).
    /// </summary>
    public async Task<List<ReportDish>> DishesAsync(ReportRange range, int? limit, CancellationToken cancellationToken)
    {
        var rows = await (
                from item in db.OrderItems.AsNoTracking()
                join order in db.Orders on item.OrderId equals order.Id
                join menu in db.DailyMenus on order.MenuId equals menu.Id
                join menuItem in db.DailyMenuItems on item.MenuItemId equals menuItem.Id
                join dish in db.Dishes on menuItem.DishId equals (long?)dish.Id into dishMatch
                from dish in dishMatch.DefaultIfEmpty()
                join set in db.DishSets on menuItem.SetId equals (long?)set.Id into setMatch
                from set in setMatch.DefaultIfEmpty()
                where order.Status != OrderStatus.Cancelled && menu.Date >= range.Start && menu.Date <= range.End
                group item by new { menuItem.DishId, menuItem.SetId, Name = dish != null ? dish.Name : set!.Name } into byRow
                select new
                {
                    byRow.Key.DishId,
                    byRow.Key.SetId,
                    byRow.Key.Name,
                    Qty = byRow.Sum(item => (long)item.Qty),
                    Total = byRow.Sum(item => item.LineTotal),
                })
            .ToListAsync(cancellationToken);

        var sorted = rows
            .OrderByDescending(row => row.Qty)
            .ThenByDescending(row => row.Total)
            .ThenBy(row => row.Name, StringComparer.Ordinal)
            .ThenBy(row => row.SetId ?? 0)
            .ThenBy(row => row.DishId ?? 0)
            .Select(row => new ReportDish(row.DishId, row.Name, row.Qty, row.Total, row.SetId, row.SetId != null));
        return (limit is { } max ? sorted.Take(max) : sorted).ToList();
    }

    /// <summary>
    /// Orders of <paramref name="range"/> by address: the cook's shared addresses by order count then total, and every
    /// personal address in one unnamed row, then the pickup orders (no address, 19-qadam) in a row of their own last (a
    /// customer's home is not the cook's report). Totals add up to sales.
    /// </summary>
    public async Task<List<ReportAddress>> AddressesAsync(ReportRange range, CancellationToken cancellationToken)
    {
        var rows = await (
                from order in db.Orders.AsNoTracking()
                join menu in db.DailyMenus on order.MenuId equals menu.Id
                join address in db.Addresses on order.AddressId equals address.Id
                where order.Status != OrderStatus.Cancelled && menu.Date >= range.Start && menu.Date <= range.End
                group order by new { address.Id, address.Name, address.Kind } into byAddress
                select new
                {
                    byAddress.Key.Id,
                    byAddress.Key.Name,
                    byAddress.Key.Kind,
                    Orders = byAddress.LongCount(),
                    Total = byAddress.Sum(order => order.Total),
                })
            .ToListAsync(cancellationToken);

        var shared = rows
            .Where(row => row.Kind == AddressKind.Shared)
            .OrderByDescending(row => row.Orders)
            .ThenByDescending(row => row.Total)
            .ThenBy(row => row.Name, StringComparer.Ordinal)
            .Select(row => new ReportAddress(row.Id, row.Name, false, row.Orders, row.Total))
            .ToList();
        var personal = rows.Where(row => row.Kind == AddressKind.Personal).ToList();
        if (personal.Count > 0)
        {
            shared.Add(new ReportAddress(null, null, true, personal.Sum(row => row.Orders), checked(personal.Sum(row => row.Total))));
        }

        var pickup = await (
                from order in db.Orders.AsNoTracking()
                join menu in db.DailyMenus on order.MenuId equals menu.Id
                where order.AddressId == null && order.Status != OrderStatus.Cancelled && menu.Date >= range.Start && menu.Date <= range.End
                group order by 1 into all
                select new { Orders = all.LongCount(), Total = all.Sum(order => order.Total) })
            .FirstOrDefaultAsync(cancellationToken);
        if (pickup is { Orders: > 0 })
        {
            shared.Add(new ReportAddress(null, null, false, pickup.Orders, pickup.Total, Pickup: true));
        }

        return shared;
    }

    /// <summary>What the cook's customers owe now, by the customer list's own formula.</summary>
    public async Task<ReportUnpaid> UnpaidAsync(CancellationToken cancellationToken)
    {
        var debts = (await CustomerDebt.ComputeManyAsync(db, cancellationToken)).Values.ToList();
        return new ReportUnpaid(
            checked(debts.Sum(debt => debt.Total)),
            checked(debts.Sum(debt => Math.Max(0, -debt.LedgerBalance))),
            debts.Count(debt => debt.Total > 0));
    }
}
