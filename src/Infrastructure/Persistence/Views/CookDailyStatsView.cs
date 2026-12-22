using Microsoft.EntityFrameworkCore;

namespace Preppa.Infrastructure.Persistence.Views;

/// <summary>The <c>v_cook_daily_stats</c> materialized view (SPEC "Metrikalar ta'riflari").</summary>
public static class CookDailyStatsView
{
    /// <summary>Refreshes the view without blocking readers (needs its unique index on cook_id, date).</summary>
    public const string RefreshSql = "REFRESH MATERIALIZED VIEW CONCURRENTLY v_cook_daily_stats";

    private const string RefreshWithinFiveMinutesSql = "SET LOCAL statement_timeout = '5min'; " + RefreshSql;

    /// <summary>
    /// <see cref="RefreshSql"/> with a time limit of its own: it recounts every cook's every day, so the limit of the API's
    /// connections (one request's statement) is not for it. Run outside a transaction; the RefreshStatsView job runs it
    /// every 5 minutes.
    /// </summary>
    public static async Task RefreshAsync(DbContext db, CancellationToken cancellationToken)
    {
        var commandTimeout = db.Database.GetCommandTimeout();
        db.Database.SetCommandTimeout(TimeSpan.FromMinutes(5));
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await db.Database.ExecuteSqlRawAsync(RefreshWithinFiveMinutesSql, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        finally
        {
            db.Database.SetCommandTimeout(commandTimeout);
        }
    }
}
