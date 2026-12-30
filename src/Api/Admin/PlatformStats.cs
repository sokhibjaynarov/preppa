using Microsoft.EntityFrameworkCore;
using Preppa.Domain;
using Preppa.Domain.Analytics;
using Preppa.Domain.Cooks;
using Preppa.Domain.Finance;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Api.Admin;

/// <summary>A cook as the admin panel, the owner bot and the nightly report see them (SPEC "Metrikalar ta'riflari").</summary>
public sealed record CookOverview(
    long Id,
    string Name,
    string? Phone,
    string? District,
    CookStatus Status,
    long? PlanId,
    string? PlanName,
    DateTimeOffset? TrialEndsAt,
    string? Source,
    DateTimeOffset CreatedAt,
    IReadOnlyCollection<int> WorkDays,
    long OrdersToday,
    long GmvToday,
    bool MenuToday,
    bool ActiveToday,
    bool WorkDayToday,
    long Orders7Days,
    long Gmv7Days,
    long Orders30Days,
    bool WeeklyActive,
    int ActiveStreak,
    int MissedMenuDays,
    DateTimeOffset? LastActivity,
    long PlatformDebt,
    long OverdueDebt,
    bool HasOwner);

/// <summary>
/// The platform's totals over the working cooks (<see cref="CookMetrics.IsWorking"/>): the panel's KPIs,
/// <c>/stats</c> and the nightly report's header.
/// </summary>
public sealed record PlatformTotals(
    int Cooks, int ActiveToday, int WeeklyActive, long OrdersToday, long GmvToday, long Orders7Days, long Gmv7Days)
{
    public static PlatformTotals Of(IEnumerable<CookOverview> cooks)
    {
        var working = cooks.Where(cook => CookMetrics.IsWorking(cook.Status)).ToList();
        return new PlatformTotals(
            working.Count,
            working.Count(cook => cook.ActiveToday),
            working.Count(cook => cook.WeeklyActive),
            working.Sum(cook => cook.OrdersToday),
            working.Sum(cook => cook.GmvToday),
            working.Sum(cook => cook.Orders7Days),
            working.Sum(cook => cook.Gmv7Days));
    }
}

/// <summary>One day of the platform for the 30-day chart.</summary>
public sealed record PlatformDay(DateOnly Date, long Orders, long Gmv, int ActiveCooks);

/// <summary>From a visit of a cook's public site to an order, (<see cref="PlatformStats.SiteAsync"/>).</summary>
/// <param name="CartsOpened">Carts that the Mini App opened in Telegram.</param>
public sealed record SiteFunnel(int Visits, int Carts, int CartsOpened, int Orders);

/// <summary>
/// Reads every cook's numbers in one pass (platform code: no tenant, filters ignored on purpose). Everything comes
/// from <c>v_cook_daily_stats</c> (refreshed every 5 minutes) with the <see cref="CookMetrics"/> formulas, so the
/// panel, <c>/stats</c> and the nightly report never disagree. Cooks are tens, days 60: plain in-memory work.
/// </summary>
public sealed class PlatformStats(PreppaDbContext db, TimeProvider time)
{
    /// <summary>Days of stats read for streaks and missed days; a longer streak shows as this many.</summary>
    public const int WindowDays = 60;

    public DateTimeOffset Now => time.GetUtcNow();

    /// <param name="onlyCookIds">Only these cooks (tests share one database); null: every cook.</param>
    public async Task<IReadOnlyList<CookOverview>> CooksAsync(
        DateTimeOffset now, IReadOnlyCollection<long>? onlyCookIds, CancellationToken cancellationToken)
    {
        var today = TashkentTime.Today(now);
        var from = today.AddDays(-(WindowDays - 1));

        var scope = onlyCookIds?.ToList();
        var cooks = await db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
            .AsNoTracking()
            .Where(cook => scope == null || scope.Contains(cook.Id))
            .Select(cook => new
            {
                cook.Id,
                cook.DisplayName,
                cook.Phone,
                cook.District,
                cook.Status,
                cook.PlanId,
                cook.TrialEndsAt,
                cook.Source,
                cook.CreatedAt,
                cook.WorkDays,
                cook.DefaultDeadline,
                cook.LastActiveAt,
                HasOwner = cook.OwnerUserId != null,
            })
            .ToListAsync(cancellationToken);
        var ids = cooks.Select(cook => cook.Id).ToList();

        var plans = await db.Plans.AsNoTracking().ToDictionaryAsync(plan => plan.Id, cancellationToken);

        var stats = (await db.CookDailyStats.IgnoreQueryFilters([TenantFilter.Name])
                .AsNoTracking()
                .Where(stat => ids.Contains(stat.CookId) && stat.Date >= from && stat.Date <= today)
                .ToListAsync(cancellationToken))
            .ToLookup(stat => stat.CookId);

        var todayDeadlines = await db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name])
            .AsNoTracking()
            .Where(menu => ids.Contains(menu.CookId) && menu.Date == today && menu.Status != MenuStatus.Cancelled)
            .ToDictionaryAsync(menu => menu.CookId, menu => menu.DeadlineAt, cancellationToken);

        var lastPublished = await db.Events.IgnoreQueryFilters([TenantFilter.Name])
            .AsNoTracking()
            .Where(e => ids.Contains(e.CookId) && e.Type == EventType.MenuPublished)
            .GroupBy(e => e.CookId)
            .Select(group => new { CookId = group.Key, At = group.Max(e => e.CreatedAt) })
            .ToDictionaryAsync(row => row.CookId, row => row.At, cancellationToken);

        var invoices = await db.Invoices.IgnoreQueryFilters([TenantFilter.Name])
            .AsNoTracking()
            .Where(invoice => ids.Contains(invoice.CookId) && invoice.Status == InvoiceStatus.Pending)
            .Select(invoice => new { invoice.CookId, invoice.Amount, invoice.DueAt })
            .ToListAsync(cancellationToken);
        var debts = invoices.ToLookup(invoice => invoice.CookId);

        return cooks.Select(cook =>
        {
            var days = stats[cook.Id].ToDictionary(stat => stat.Date, CookDay.From);
            CookDay Day(DateOnly date) => days.GetValueOrDefault(date);

            var since = TashkentTime.Today(cook.CreatedAt) > from ? TashkentTime.Today(cook.CreatedAt) : from;
            var todayCounts = CookMetrics.TodayCounts(
                now, todayDeadlines.TryGetValue(cook.Id, out var deadline) ? deadline : null, cook.DefaultDeadline);
            var plan = cook.PlanId is { } planId ? plans.GetValueOrDefault(planId) : null;
            var lastActivity = Later(cook.LastActiveAt, lastPublished.TryGetValue(cook.Id, out var published) ? published : null);
            var todayStat = Day(today);

            return new CookOverview(
                cook.Id,
                cook.DisplayName,
                cook.Phone,
                cook.District,
                cook.Status,
                cook.PlanId,
                plan?.Name,
                cook.TrialEndsAt,
                cook.Source,
                cook.CreatedAt,
                cook.WorkDays,
                OrdersToday: todayStat.Orders,
                GmvToday: todayStat.Gmv,
                MenuToday: todayStat.MenuPublished,
                ActiveToday: todayStat.Active,
                WorkDayToday: CookMetrics.IsWorkDay(today, cook.WorkDays),
                Orders7Days: Sum(days, today.AddDays(-6), today, day => day.Orders),
                Gmv7Days: Sum(days, today.AddDays(-6), today, day => day.Gmv),
                Orders30Days: Sum(days, today.AddDays(-29), today, day => day.Orders),
                WeeklyActive: CookMetrics.WeeklyActive(Day, cook.WorkDays, today),
                ActiveStreak: CookMetrics.ActiveStreak(Day, cook.WorkDays, today, todayCounts, since),
                MissedMenuDays: CookMetrics.MissedMenuDays(Day, cook.WorkDays, today, todayCounts, since),
                LastActivity: lastActivity,
                PlatformDebt: debts[cook.Id].Sum(invoice => invoice.Amount),
                OverdueDebt: debts[cook.Id].Where(invoice => BillingRules.IsOverdue(invoice.DueAt, now)).Sum(invoice => invoice.Amount),
                HasOwner: cook.HasOwner);
        }).ToList();
    }

    /// <summary>
    /// The cooks that count for the platform's numbers (KPIs, MRR, trials, <c>/stats</c>, the nightly report): those
    /// with an owner. A cook made in the admin panel and not handed over yet has no one running it, no trial and no
    /// bill (docs/superpowers/specs/2026-12-10-cook-handover.md); it is listed in the panel, not counted.
    /// </summary>
    public async Task<IReadOnlyList<CookOverview>> OwnedCooksAsync(
        DateTimeOffset now, IReadOnlyCollection<long>? onlyCookIds, CancellationToken cancellationToken) =>
        [.. (await CooksAsync(now, onlyCookIds, cancellationToken)).Where(cook => cook.HasOwner)];

    /// <summary>MRR over the given cooks (see <see cref="CookMetrics.Mrr"/>).</summary>
    public async Task<long> MrrAsync(IReadOnlyList<CookOverview> cooks, CancellationToken cancellationToken)
    {
        var plans = await db.Plans.AsNoTracking().ToDictionaryAsync(plan => plan.Id, cancellationToken);
        return CookMetrics.Mrr(cooks
            .Where(cook => cook.PlanId is { } id && plans.ContainsKey(id))
            .Select(cook => new MrrInput(cook.Status, plans[cook.PlanId!.Value].MonthlyPrice, plans[cook.PlanId!.Value].PerOrderPrice, cook.Orders30Days)));
    }

    /// <summary>
    /// The last <paramref name="days"/> days of the platform: orders, GMV and active cooks per day, over the cooks
    /// working now with an owner (the same cooks as <see cref="PlatformTotals"/> of <see cref="OwnedCooksAsync"/>, so today's point equals the KPI cards).
    /// </summary>
    public async Task<IReadOnlyList<PlatformDay>> DaysAsync(
        DateTimeOffset now, int days, IReadOnlyCollection<long>? onlyCookIds, CancellationToken cancellationToken)
    {
        var today = TashkentTime.Today(now);
        var from = today.AddDays(-(days - 1));
        var scope = onlyCookIds?.ToList();
        var working = db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
            .Where(cook => CookMetrics.WorkingStatuses.Contains(cook.Status) && cook.OwnerUserId != null)
            .Select(cook => cook.Id);
        var rows = await db.CookDailyStats.IgnoreQueryFilters([TenantFilter.Name])
            .AsNoTracking()
            .Where(stat => (scope == null || scope.Contains(stat.CookId)) && working.Contains(stat.CookId)
                && stat.Date >= from && stat.Date <= today)
            .GroupBy(stat => stat.Date)
            .Select(group => new
            {
                Date = group.Key,
                Orders = group.Sum(stat => stat.Orders),
                Gmv = group.Sum(stat => stat.Gmv),
                Active = group.Count(stat => stat.MenuPublished && stat.Orders > 0),
            })
            .ToDictionaryAsync(row => row.Date, cancellationToken);

        return Enumerable.Range(0, days)
            .Select(offset => from.AddDays(offset))
            .Select(date => rows.TryGetValue(date, out var row)
                ? new PlatformDay(date, row.Orders, row.Gmv, row.Active)
                : new PlatformDay(date, 0, 0, 0))
            .ToList();
    }

    /// <summary>One cook's last <paramref name="days"/> days (an empty day where the view has no row).</summary>
    public async Task<IReadOnlyList<(DateOnly Date, CookDay Day)>> CookDaysAsync(
        long cookId, DateTimeOffset now, int days, CancellationToken cancellationToken)
    {
        var today = TashkentTime.Today(now);
        var from = today.AddDays(-(days - 1));
        var rows = await db.CookDailyStats.IgnoreQueryFilters([TenantFilter.Name])
            .AsNoTracking()
            .Where(stat => stat.CookId == cookId && stat.Date >= from && stat.Date <= today)
            .ToDictionaryAsync(stat => stat.Date, CookDay.From, cancellationToken);
        return Enumerable.Range(0, days)
            .Select(offset => from.AddDays(offset))
            .Select(date => (date, rows.GetValueOrDefault(date)))
            .ToList();
    }

    /// <summary>
    /// One cook's public site over the last <paramref name="days"/> days (21-qadam): how many came, took a cart to Telegram,
    /// opened it there and ordered. Not in the view: the first three are <c>cook_site_days</c>, an estimate that anybody can
    /// add to. A cancelled order is none, as everywhere.
    /// </summary>
    public async Task<SiteFunnel> SiteAsync(long cookId, DateTimeOffset now, int days, CancellationToken cancellationToken)
    {
        var from = TashkentTime.Today(now).AddDays(-(days - 1));
        var counts = await db.CookSiteDays.IgnoreQueryFilters([TenantFilter.Name])
            .Where(day => day.CookId == cookId && day.Date >= from)
            .GroupBy(day => day.CookId)
            .Select(group => new { Visits = group.Sum(day => day.Visits), Carts = group.Sum(day => day.Carts), Opened = group.Sum(day => day.CartsOpened) })
            .SingleOrDefaultAsync(cancellationToken);
        var since = TashkentTime.At(from, TimeOnly.MinValue);
        var orders = await db.Orders.IgnoreQueryFilters([TenantFilter.Name])
            .CountAsync(order => order.CookId == cookId && order.Source == OrderSource.Site && order.Status != OrderStatus.Cancelled && order.CreatedAt >= since, cancellationToken);
        return new SiteFunnel(counts?.Visits ?? 0, counts?.Carts ?? 0, counts?.Opened ?? 0, orders);
    }

    /// <summary>Refreshes <c>v_cook_daily_stats</c> now (outside any transaction), for a report that must be current.</summary>
    public Task RefreshAsync(CancellationToken cancellationToken) =>
        Infrastructure.Persistence.Views.CookDailyStatsView.RefreshAsync(db, cancellationToken);

    private static long Sum(Dictionary<DateOnly, CookDay> days, DateOnly from, DateOnly to, Func<CookDay, long> value) =>
        days.Where(day => day.Key >= from && day.Key <= to).Sum(day => value(day.Value));

    private static DateTimeOffset? Later(DateTimeOffset? a, DateTimeOffset? b) =>
        a is null ? b : b is null ? a : a > b ? a : b;
}
