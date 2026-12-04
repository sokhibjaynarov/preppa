using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Auth;
using Oshpazim.Domain.Analytics;
using Oshpazim.Domain.Cooks;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Api.Admin;

/// <param name="Cooks">Cooks still working with the platform: trial, active and past_due.</param>
/// <param name="ActiveWeek">"Haftalik faol" cooks (3+ active work days of the last 7).</param>
/// <param name="OverdueCooks">Cooks with a pending invoice past its due date.</param>
public sealed record DashboardKpis(
    int ActiveToday,
    int ActiveWeek,
    int Cooks,
    long OrdersToday,
    long GmvToday,
    long Mrr,
    int Trials,
    int OverdueCooks,
    long OverdueAmount);

public enum AttentionKind
{
    NoMenu,
    TrialEnding,
    PaymentOverdue,
    BotRemoved,
    Errors,
}

/// <summary>One "E'tibor talab qiladi" row. <see cref="CookId"/> is null for the platform bot's errors.</summary>
/// <param name="Days">No menu: missed work days; trial ending: days left.</param>
/// <param name="Amount">Payment overdue: the overdue sum, whole so'm.</param>
/// <param name="Group">Bot removed: the group's title.</param>
/// <param name="Count">Errors: errors in the last 24 hours.</param>
/// <param name="At">Bot removed: when.</param>
public sealed record AttentionItem(
    AttentionKind Kind,
    long? CookId,
    string? CookName,
    int? Days = null,
    long? Amount = null,
    string? Group = null,
    int? Count = null,
    DateTimeOffset? At = null);

public sealed record DashboardResponse(DashboardKpis Kpis, IReadOnlyList<PlatformDay> Days, IReadOnlyList<AttentionItem> Attention);

public static class AdminDashboardEndpoints
{
    public const int ChartDays = 30;

    /// <summary>Errors in 24 hours that put a bot on the list.</summary>
    public const int ErrorsAlert = 5;

    /// <summary>A removed bot stays on the list this long.</summary>
    public static readonly TimeSpan BotRemovedShown = TimeSpan.FromDays(7);

    /// <summary><c>GET /api/admin/dashboard</c> (SPEC "Super-admin panel" 1): owner and support.</summary>
    public static IEndpointRouteBuilder MapAdminDashboardEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGroup("/api/admin").RequireAuthorization(Policies.Admin).MapGet("dashboard", GetAsync);
        return endpoints;
    }

    private static async Task<DashboardResponse> GetAsync(PlatformStats stats, OshpazimDbContext db, CancellationToken cancellationToken) =>
        await BuildAsync(stats, db, null, cancellationToken);

    /// <param name="onlyCookIds">Only these cooks (tests share one database); null: every cook.</param>
    public static async Task<DashboardResponse> BuildAsync(
        PlatformStats stats, OshpazimDbContext db, IReadOnlyCollection<long>? onlyCookIds, CancellationToken cancellationToken)
    {
        var now = stats.Now;
        var cooks = await stats.CooksAsync(now, onlyCookIds, cancellationToken);
        var working = cooks.Where(cook => cook.Status is CookStatus.Trial or CookStatus.Active or CookStatus.PastDue).ToList();

        var kpis = new DashboardKpis(
            ActiveToday: cooks.Count(cook => cook.ActiveToday),
            ActiveWeek: cooks.Count(cook => cook.WeeklyActive),
            Cooks: working.Count,
            OrdersToday: cooks.Sum(cook => cook.OrdersToday),
            GmvToday: cooks.Sum(cook => cook.GmvToday),
            Mrr: await stats.MrrAsync(cooks, cancellationToken),
            Trials: cooks.Count(cook => cook.Status == CookStatus.Trial),
            OverdueCooks: cooks.Count(cook => cook.OverdueDebt > 0),
            OverdueAmount: cooks.Sum(cook => cook.OverdueDebt));

        var attention = new List<AttentionItem>();
        attention.AddRange(cooks
            .Where(cook => CookMetrics.ChurnRisk(cook.Status, cook.MissedMenuDays))
            .OrderByDescending(cook => cook.MissedMenuDays)
            .Select(cook => new AttentionItem(AttentionKind.NoMenu, cook.Id, cook.Name, Days: cook.MissedMenuDays)));
        attention.AddRange(cooks
            .Where(cook => cook.Status == CookStatus.Trial && cook.TrialEndsAt is { } end
                && CookMetrics.TrialDaysLeft(end, now) is >= 0 and <= CookMetrics.TrialEndingDays)
            .OrderBy(cook => cook.TrialEndsAt)
            .Select(cook => new AttentionItem(
                AttentionKind.TrialEnding, cook.Id, cook.Name, Days: CookMetrics.TrialDaysLeft(cook.TrialEndsAt!.Value, now))));
        attention.AddRange(cooks
            .Where(cook => cook.OverdueDebt > 0)
            .OrderByDescending(cook => cook.OverdueDebt)
            .Select(cook => new AttentionItem(AttentionKind.PaymentOverdue, cook.Id, cook.Name, Amount: cook.OverdueDebt)));

        var names = cooks.ToDictionary(cook => cook.Id, cook => cook.Name);
        var ids = names.Keys.ToList();
        var removedSince = now - BotRemovedShown;
        var removed = await db.TgGroups.IgnoreQueryFilters([TenantFilter.Name])
            .AsNoTracking()
            .Where(group => ids.Contains(group.CookId)
                && (group.BotStatus == GroupBotStatus.Left || group.BotStatus == GroupBotStatus.Kicked)
                && group.BotRemovedAt >= removedSince)
            .OrderByDescending(group => group.BotRemovedAt)
            .Select(group => new { group.CookId, group.Title, group.BotRemovedAt })
            .ToListAsync(cancellationToken);
        attention.AddRange(removed.Select(group =>
            new AttentionItem(AttentionKind.BotRemoved, group.CookId, names[group.CookId], Group: group.Title, At: group.BotRemovedAt)));

        var errorsSince = now.AddHours(-24);
        var errors = await db.BotErrors.IgnoreQueryFilters([TenantFilter.Name])
            .AsNoTracking()
            .Where(error => error.CreatedAt >= errorsSince
                && (error.CookId == null ? onlyCookIds == null : ids.Contains(error.CookId.Value)))
            .GroupBy(error => error.CookId)
            .Select(group => new { CookId = group.Key, Count = group.Count() })
            .Where(row => row.Count >= ErrorsAlert)
            .OrderByDescending(row => row.Count)
            .ToListAsync(cancellationToken);
        attention.AddRange(errors.Select(row => new AttentionItem(
            AttentionKind.Errors, row.CookId, row.CookId is { } id ? names.GetValueOrDefault(id) : null, Count: row.Count)));

        return new DashboardResponse(kpis, await stats.DaysAsync(now, ChartDays, onlyCookIds, cancellationToken), attention);
    }
}
