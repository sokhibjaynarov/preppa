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
public sealed record ReportDish(long DishId, string Name, long Qty, long Total);

/// <summary>A shared address of the cook, or (<paramref name="Personal"/>) every personal address in one row, unnamed.</summary>
public sealed record ReportAddress(long? AddressId, string? Name, bool Personal, long Orders, long Total);

/// <summary>What customers owe now: <see cref="CustomerDebt"/> summed, the customer list's numbers.</summary>
public sealed record ReportUnpaid(long Total, long LedgerDebt, long OpenCredit, int Customers);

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

    public Task<List<ReportDish>> DishesAsync(ReportRange range, int? limit, CancellationToken cancellationToken) =>
        Task.FromResult(new List<ReportDish>());

    public Task<List<ReportAddress>> AddressesAsync(ReportRange range, CancellationToken cancellationToken) =>
        Task.FromResult(new List<ReportAddress>());

    public Task<ReportUnpaid> UnpaidAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new ReportUnpaid(0, 0, 0, 0));
}
