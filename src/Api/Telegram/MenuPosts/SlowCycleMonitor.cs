using Sentry;

namespace Oshpazim.Api.Telegram.MenuPosts;

/// <summary>
/// Decides when UpdateMenuPosts cycles have stayed slow: after <c>consecutiveLimit</c> slow cycles in a row it says
/// "alert" once, and stays quiet until a normal cycle re-arms it. A cycle is slow only when it is longer than the
/// threshold (equal is normal). Per-process, in-memory state.
/// </summary>
public sealed class SlowCycleMonitor(TimeSpan threshold, int consecutiveLimit = SlowCycleMonitor.DefaultConsecutiveLimit)
{
    public const int DefaultConsecutiveLimit = 3;

    private readonly Lock gate = new();
    private int slowInARow;
    private bool alerted;

    public TimeSpan Threshold { get; } = threshold;

    public int ConsecutiveLimit { get; } = consecutiveLimit;

    public bool IsSlow(TimeSpan elapsed) => elapsed > Threshold;

    /// <summary>Records one finished cycle; true exactly when an alert should be sent now.</summary>
    public bool Record(TimeSpan elapsed)
    {
        lock (gate)
        {
            if (!IsSlow(elapsed))
            {
                slowInARow = 0;
                alerted = false;
                return false;
            }

            slowInARow++;
            if (slowInARow < ConsecutiveLimit || alerted)
            {
                return false;
            }

            alerted = true;
            return true;
        }
    }
}

/// <summary>Tells the owner that menu post update cycles stay slow. Numbers only, never a post, chat or menu id.</summary>
public interface ISlowCycleAlert
{
    void Raise(int posts, TimeSpan elapsed, TimeSpan threshold, int consecutiveCycles);
}

/// <summary>
/// Reports one finished UpdateMenuPosts cycle, with no database: a slow cycle is a Warning, a cycle with posts
/// Information, an empty or failed one Debug (an empty cycle every 30 s would be about 2880 lines a day), and every
/// cycle feeds the <see cref="SlowCycleMonitor"/>, whose alert goes to <see cref="ISlowCycleAlert"/>. A failed cycle
/// is logged as an error by the caller.
/// </summary>
public sealed class SlowCycleReporter(ILogger logger, SlowCycleMonitor monitor, ISlowCycleAlert alert)
{
    public void Report(int posts, TimeSpan elapsed, bool failed)
    {
        var elapsedMs = (long)elapsed.TotalMilliseconds;
        if (monitor.IsSlow(elapsed))
        {
            logger.LogWarning("Menu post update cycle was slow: {Posts} posts, {ElapsedMs} ms (limit {ThresholdMs} ms).",
                posts, elapsedMs, (long)monitor.Threshold.TotalMilliseconds);
        }
        else if (posts > 0 && !failed)
        {
            logger.LogInformation("Menu post update cycle: {Posts} posts, {ElapsedMs} ms.", posts, elapsedMs);
        }
        else
        {
            logger.LogDebug("Menu post update cycle: {Posts} posts, {ElapsedMs} ms, failed {Failed}.", posts, elapsedMs, failed);
        }

        if (monitor.Record(elapsed))
        {
            alert.Raise(posts, elapsed, monitor.Threshold, monitor.ConsecutiveLimit);
        }
    }
}

/// <summary>
/// Sentry's logging integration turns a Warning into a breadcrumb only, so the event is captured explicitly. The
/// message is constant (Sentry groups it); without a DSN the hub is disabled and the call does nothing.
/// </summary>
public sealed class SentrySlowCycleAlert(IHub hub, ILogger<SentrySlowCycleAlert> logger) : ISlowCycleAlert
{
    public const string Message = "UpdateMenuPosts cycles are slow";

    public static SentryEvent BuildEvent(int posts, long elapsedMs, long thresholdMs, int consecutiveCycles)
    {
        var evt = new SentryEvent { Message = new SentryMessage { Message = Message }, Level = SentryLevel.Warning };
        evt.SetExtra("posts", posts);
        evt.SetExtra("elapsed_ms", elapsedMs);
        evt.SetExtra("threshold_ms", thresholdMs);
        evt.SetExtra("consecutive_cycles", consecutiveCycles);
        return evt;
    }

    public void Raise(int posts, TimeSpan elapsed, TimeSpan threshold, int consecutiveCycles)
    {
        try
        {
            if (hub.IsEnabled)
            {
                hub.CaptureEvent(BuildEvent(posts, (long)elapsed.TotalMilliseconds, (long)threshold.TotalMilliseconds, consecutiveCycles));
            }
        }
        catch (Exception error)
        {
            // An alert must never break the update loop. Only the exception type is logged, never its message.
            logger.LogWarning("Slow-cycle alert to Sentry failed ({ExceptionType}).", error.GetType().Name);
        }
    }
}
