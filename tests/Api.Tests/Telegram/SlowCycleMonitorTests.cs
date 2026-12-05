using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Sentry;
using Oshpazim.Api.Telegram.MenuPosts;

namespace Oshpazim.Api.Tests.Telegram;

/// <summary>Pure logic of the UpdateMenuPosts slow-cycle alert (step 15, B5 is measured first): no database.</summary>
public sealed class SlowCycleMonitorTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan Slow = TimeSpan.FromSeconds(25);
    private static readonly TimeSpan Normal = TimeSpan.FromSeconds(1);

    private static SlowCycleMonitor Monitor() => new(Limit, 3);

    [Fact]
    public void ThreeSlowInARow_AlertOnce_ThenNoRepeat_UntilANormalCycleRearms()
    {
        var monitor = Monitor();

        Assert.False(monitor.Record(Slow));
        Assert.False(monitor.Record(Slow));
        Assert.True(monitor.Record(Slow));
        Assert.False(monitor.Record(Slow));

        Assert.False(monitor.Record(Normal));
        Assert.False(monitor.Record(Slow));
        Assert.False(monitor.Record(Slow));
        Assert.True(monitor.Record(Slow));
    }

    [Fact]
    public void NormalCycleBetweenSlowOnes_ResetsTheCount()
    {
        var monitor = Monitor();

        Assert.False(monitor.Record(Slow));
        Assert.False(monitor.Record(Slow));
        Assert.False(monitor.Record(Normal));
        Assert.False(monitor.Record(Slow));
        Assert.False(monitor.Record(Slow));
    }

    [Fact]
    public void ExactlyTheThreshold_IsNotSlow()
    {
        var monitor = Monitor();

        Assert.False(monitor.IsSlow(Limit));
        Assert.True(monitor.IsSlow(Limit + TimeSpan.FromMilliseconds(1)));
        for (var i = 0; i < 5; i++)
        {
            Assert.False(monitor.Record(Limit));
        }
    }
}

public sealed class SlowCycleReporterTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    private sealed record Entry(LogLevel Level, IReadOnlyDictionary<string, object?> State);

    private sealed class CapturingLogger : ILogger
    {
        public List<Entry> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var values = (state as IEnumerable<KeyValuePair<string, object?>>)?.ToDictionary(pair => pair.Key, pair => pair.Value)
                ?? new Dictionary<string, object?>();
            Entries.Add(new Entry(logLevel, values));
        }
    }

    private sealed class FakeAlert : ISlowCycleAlert
    {
        public List<(int Posts, TimeSpan Elapsed, TimeSpan Threshold, int Consecutive)> Raised { get; } = [];

        public void Raise(int posts, TimeSpan elapsed, TimeSpan threshold, int consecutiveCycles) =>
            Raised.Add((posts, elapsed, threshold, consecutiveCycles));
    }

    private static (SlowCycleReporter Reporter, CapturingLogger Log, FakeAlert Alert) Create()
    {
        var log = new CapturingLogger();
        var alert = new FakeAlert();
        return (new SlowCycleReporter(log, new SlowCycleMonitor(Limit, 3), alert), log, alert);
    }

    [Fact]
    public void FastCycleWithPosts_LogsInformationWithNumbers()
    {
        var (reporter, log, alert) = Create();

        reporter.Report(4, TimeSpan.FromMilliseconds(1500), failed: false);

        var entry = Assert.Single(log.Entries);
        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.Equal(4, entry.State["Posts"]);
        Assert.Equal(1500L, entry.State["ElapsedMs"]);
        Assert.Empty(alert.Raised);
    }

    [Fact]
    public void FastEmptyCycle_LogsDebug()
    {
        var (reporter, log, _) = Create();

        reporter.Report(0, TimeSpan.FromMilliseconds(20), failed: false);

        Assert.Equal(LogLevel.Debug, Assert.Single(log.Entries).Level);
    }

    [Fact]
    public void FastFailedCycle_LogsDebug_NotInformation()
    {
        var (reporter, log, _) = Create();

        reporter.Report(3, TimeSpan.FromMilliseconds(20), failed: true);

        Assert.Equal(LogLevel.Debug, Assert.Single(log.Entries).Level);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(5, false)]
    [InlineData(0, true)]
    public void SlowCycle_LogsWarning(int posts, bool failed)
    {
        var (reporter, log, _) = Create();

        reporter.Report(posts, TimeSpan.FromSeconds(25), failed);

        var entry = Assert.Single(log.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Equal(25_000L, entry.State["ElapsedMs"]);
    }

    [Fact]
    public void ThreeSlowCycles_RaiseExactlyOneAlert_WithTheNumbers()
    {
        var (reporter, _, alert) = Create();

        for (var i = 0; i < 4; i++)
        {
            reporter.Report(7, TimeSpan.FromSeconds(25), failed: false);
        }

        var raised = Assert.Single(alert.Raised);
        Assert.Equal((7, TimeSpan.FromSeconds(25), Limit, 3), raised);
    }
}

public sealed class SentrySlowCycleAlertTests(ApiPostgresFixture fixture)
{
    [Fact]
    public void BuildEvent_HasConstantMessage_WarningLevel_AndOnlyNumbers()
    {
        var evt = SentrySlowCycleAlert.BuildEvent(7, 25_000, 20_000, 3);

        Assert.Equal("UpdateMenuPosts cycles are slow", evt.Message?.Message);
        Assert.Equal(SentryLevel.Warning, evt.Level);
        Assert.Empty(evt.Tags);
        Assert.Equal(
            new Dictionary<string, object?> { ["posts"] = 7, ["elapsed_ms"] = 25_000L, ["threshold_ms"] = 20_000L, ["consecutive_cycles"] = 3 },
            evt.Extra.ToDictionary(pair => pair.Key, pair => pair.Value));
    }

    [Fact]
    public void SharedHost_ResolvesTheAlert_SoIHubIsRegistered_AndRaiseWithoutDsnDoesNotThrow()
    {
        var alert = fixture.Services.GetRequiredService<ISlowCycleAlert>();

        Assert.IsType<SentrySlowCycleAlert>(alert);
        alert.Raise(1, TimeSpan.FromSeconds(25), TimeSpan.FromSeconds(20), 3);
    }

    /// <summary>A failing Sentry never breaks the update loop, but leaves a Warning with the exception type only.</summary>
    [Fact]
    public void Raise_WhenSentryThrows_DoesNotThrow_AndLogsOnlyTheExceptionTypeAtWarning()
    {
        var log = new ListLogger();
        var alert = new SentrySlowCycleAlert(ThrowingHub.Create(), log);

        alert.Raise(7, TimeSpan.FromSeconds(25), TimeSpan.FromSeconds(20), 3);

        var entry = Assert.Single(log.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Null(entry.Exception);
        Assert.Equal(nameof(InvalidOperationException), entry.State["ExceptionType"]);
        Assert.Equal(["ExceptionType", "{OriginalFormat}"], entry.State.Keys.Order(StringComparer.Ordinal));
        Assert.DoesNotContain(ThrowingHub.Detail, entry.Message, StringComparison.Ordinal);
    }

    private sealed record LogEntry(LogLevel Level, string Message, IReadOnlyDictionary<string, object?> State, Exception? Exception);

    private sealed class ListLogger : ILogger<SentrySlowCycleAlert>
    {
        public List<LogEntry> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var values = (state as IEnumerable<KeyValuePair<string, object?>>)?.ToDictionary(pair => pair.Key, pair => pair.Value)
                ?? new Dictionary<string, object?>();
            Entries.Add(new LogEntry(logLevel, formatter(state, exception), values, exception));
        }
    }

    /// <summary>An enabled hub whose every other member throws (a broken Sentry transport).</summary>
    public class ThrowingHub : DispatchProxy
    {
        public const string Detail = "transport detail that must not be logged";

        public static IHub Create() => Create<IHub, ThrowingHub>();

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod?.Name == "get_IsEnabled" ? true : throw new InvalidOperationException(Detail);
    }
}
