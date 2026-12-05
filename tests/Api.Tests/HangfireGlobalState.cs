namespace Oshpazim.Api.Tests;

/// <summary>
/// Hangfire keeps its log provider and job storage in process-wide statics (<c>GlobalConfiguration</c>), set by whichever
/// host resolves its configuration last. Two test hosts with jobs on, in parallel, could leave one using the other's
/// disposed <c>LoggerFactory</c> (<c>ObjectDisposedException</c> in <c>RecurringJobManager</c>, a flaky
/// <c>HangfireDashboardTests</c>). Every test class that starts a host with <c>Jobs:Enabled</c> joins this collection,
/// which never runs in parallel with anything else.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class HangfireGlobalState
{
    public const string Name = "Hangfire global state";
}
