namespace Oshpazim.Infrastructure.Persistence.Views;

/// <summary>The <c>v_cook_daily_stats</c> materialized view (SPEC "Metrikalar ta'riflari").</summary>
public static class CookDailyStatsView
{
    /// <summary>
    /// Refreshes the view without blocking readers (needs its unique index on cook_id, date).
    /// Run outside a transaction; the RefreshStatsView job runs it every 5 minutes.
    /// </summary>
    public const string RefreshSql = "REFRESH MATERIALIZED VIEW CONCURRENTLY v_cook_daily_stats";
}
