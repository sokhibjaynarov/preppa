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
/// Sentry's logging integration turns a Warning into a breadcrumb only, so the event is captured explicitly. The
/// message is constant (Sentry groups it); without a DSN the hub is disabled and the call does nothing.
/// </summary>
public sealed class SentrySlowCycleAlert(IHub hub) : ISlowCycleAlert
{
    public const string Message = "UpdateMenuPosts cycles are slow";

    public void Raise(int posts, TimeSpan elapsed, TimeSpan threshold, int consecutiveCycles)
    {
        try
        {
            if (!hub.IsEnabled)
            {
                return;
            }

            hub.CaptureMessage(Message, scope =>
            {
                scope.SetExtra("posts", posts);
                scope.SetExtra("elapsed_ms", (long)elapsed.TotalMilliseconds);
                scope.SetExtra("threshold_ms", (long)threshold.TotalMilliseconds);
                scope.SetExtra("consecutive_cycles", consecutiveCycles);
            }, SentryLevel.Warning);
        }
        catch (Exception)
        {
            // An alert must never break the update loop.
        }
    }
}
