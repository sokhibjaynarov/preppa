using System.Globalization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Oshpazim.Api.Auth;
using Oshpazim.Domain;
using Oshpazim.Domain.Analytics;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Views;
using Oshpazim.Infrastructure.Reports;

namespace Oshpazim.Api.Cooks;

/// <summary><c>Reports</c> settings.</summary>
public sealed class ReportOptions
{
    public const string SectionName = "Reports";

    /// <summary>
    /// The stats view is refreshed when a cook opens the reports, at most this often (plan decision 9); the
    /// RefreshStatsView job still refreshes it every 5 minutes. Zero refreshes on every read (tests).
    /// </summary>
    public TimeSpan RefreshInterval { get; set; } = TimeSpan.FromSeconds(30);
}

/// <summary>
/// One refresh of <c>v_cook_daily_stats</c> per <see cref="ReportOptions.RefreshInterval"/> for the whole process: the
/// view holds every cook, so one cook's refresh is fresh for all. Concurrent reads wait for the running refresh.
/// </summary>
public sealed class ReportViewRefresher(IOptions<ReportOptions> options, TimeProvider time)
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private DateTimeOffset? last;

    /// <returns>Whether <paramref name="refresh"/> ran.</returns>
    public async Task<bool> RefreshIfStaleAsync(Func<CancellationToken, Task> refresh, CancellationToken cancellationToken)
    {
        if (!Stale())
        {
            return false;
        }

        await gate.WaitAsync(cancellationToken);
        try
        {
            if (!Stale())
            {
                return false;
            }

            await refresh(cancellationToken);
            last = time.GetUtcNow();
            return true;
        }
        finally
        {
            gate.Release();
        }
    }

    public Task<bool> RefreshIfStaleAsync(OshpazimDbContext db, CancellationToken cancellationToken) =>
        RefreshIfStaleAsync(token => db.Database.ExecuteSqlRawAsync(CookDailyStatsView.RefreshSql, token), cancellationToken);

    private bool Stale()
    {
        var interval = options.Value.RefreshInterval;
        return interval <= TimeSpan.Zero || last is not { } at || time.GetUtcNow() - at >= interval;
    }
}

/// <summary>
/// The cook's reports (SPEC "Oshpaz paneli" 9, step 12): <c>GET /api/cook/reports?granularity=day|week|month&amp;anchor=yyyy-MM-dd</c>.
/// The window ends today (Asia/Tashkent); <c>anchor</c> picks the period whose dishes and addresses are listed
/// (default today; a later date is today; a date before the window is 400).
/// </summary>
public static class CookReportEndpoints
{
    public static IServiceCollection AddCookReports(this IServiceCollection services)
    {
        services.AddOptions<ReportOptions>().BindConfiguration(ReportOptions.SectionName);
        services.AddSingleton<ReportViewRefresher>();
        return services;
    }

    public static IEndpointRouteBuilder MapCookReportEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGroup("/api/cook").RequireCookTenant().MapGet("reports", ReportAsync);
        return endpoints;
    }

    private static async Task<Results<Ok<CookReport>, ValidationProblem>> ReportAsync(
        string? granularity,
        string? anchor,
        OshpazimDbContext db,
        ReportViewRefresher refresher,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        var today = TashkentTime.Today(time.GetUtcNow());
        var errors = new Dictionary<string, string[]>();
        ReportGranularity? parsed = granularity switch
        {
            null or "day" => ReportGranularity.Day,
            "week" => ReportGranularity.Week,
            "month" => ReportGranularity.Month,
            _ => null,
        };
        if (parsed is null)
        {
            errors["granularity"] = ["day, week or month."];
        }

        var selectedDate = today;
        if (anchor is not null)
        {
            if (!DateOnly.TryParseExact(anchor, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                errors["anchor"] = ["A date, yyyy-MM-dd."];
            }
            else
            {
                selectedDate = date > today ? today : date;
            }
        }

        if (parsed is { } valid && !errors.ContainsKey("anchor") && selectedDate < ReportPeriods.Window(valid, today)[0].Start)
        {
            errors["anchor"] = ["Before the report window."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        await refresher.RefreshIfStaleAsync(db, cancellationToken);
        var report = await new CookReports(db).BuildAsync(parsed!.Value, today, ReportPeriods.BucketOf(parsed.Value, selectedDate), cancellationToken);
        return TypedResults.Ok(report);
    }
}
