using System.Threading.RateLimiting;
using Microsoft.Extensions.Options;

namespace Preppa.Api.ClientErrors;

/// <summary>Section <c>ClientErrors</c>.</summary>
public sealed class ClientErrorOptions
{
    public const string SectionName = "ClientErrors";

    /// <summary>Lines of one kind (<see cref="ClientErrorBudget"/>) at once; after them ten an hour.</summary>
    public int Burst { get; set; } = 60;
}

/// <summary>
/// The log lines all browsers together may cause: enough to see what is broken, too few to push everything else out of the
/// log, of which Docker keeps 30 MB (docs/deploy/server-setup.md). Broken screens, other errors and CSP reports count
/// separately, so many of one kind never hide another.
/// </summary>
public sealed class ClientErrorBudget(IOptions<ClientErrorOptions> options) : IDisposable
{
    public const string BrokenScreens = "broken-screens";
    public const string OtherErrors = "other-errors";
    public const string CspReports = "csp-reports";

    private readonly PartitionedRateLimiter<string> _lines = PartitionedRateLimiter.Create<string, string>(kind =>
        RateLimitPartition.GetTokenBucketLimiter(kind, _ => new TokenBucketRateLimiterOptions
        {
            TokenLimit = options.Value.Burst,
            TokensPerPeriod = 1,
            ReplenishmentPeriod = TimeSpan.FromMinutes(6),
            QueueLimit = 0,
        }));

    public bool TryTake(string kind)
    {
        using var lease = _lines.AttemptAcquire(kind);
        return lease.IsAcquired;
    }

    public void Dispose() => _lines.Dispose();
}
