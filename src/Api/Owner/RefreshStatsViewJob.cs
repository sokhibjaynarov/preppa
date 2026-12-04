using Hangfire;
using Oshpazim.Api.Admin;

namespace Oshpazim.Api.Owner;

/// <summary>
/// RefreshStatsView (SPEC "Background job'lar"), every 5 minutes: <c>REFRESH MATERIALIZED VIEW CONCURRENTLY
/// v_cook_daily_stats</c>, so the panel and the owner bot read numbers at most 5 minutes old without blocking readers.
/// </summary>
public sealed class RefreshStatsViewJob(PlatformStats stats)
{
    public const string Id = "refresh-stats-view";

    [AutomaticRetry(Attempts = 0)] // the next run is 5 minutes away
    [DisableConcurrentExecution(timeoutInSeconds: 300)]
    public Task RunAsync(CancellationToken cancellationToken) => stats.RefreshAsync(cancellationToken);
}
