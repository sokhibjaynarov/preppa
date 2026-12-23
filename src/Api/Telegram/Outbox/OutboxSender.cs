using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Telegram.Bots;

namespace Preppa.Api.Telegram.Outbox;

/// <summary>
/// Sends <c>outbox_messages</c> through <see cref="BotGateway"/>: at once when <see cref="OutboxSignal"/> fires,
/// otherwise every <see cref="PollInterval"/>. Three short steps per message: it is claimed (a lease on
/// <c>next_attempt_at</c>, <see cref="OutboxQueue"/>), Telegram is called with no database connection held, and the
/// outcome is written (<see cref="OutboxOutcomes"/>). So a slow or silent Telegram costs waiting calls, never the API's
/// connections (audit 2026-12-22).
/// Messages to one chat go in order; different chats go in parallel, up to <see cref="MaxCalls"/> at once and
/// <see cref="MaxCallsPerBot"/> per bot, and a free place is filled at once: one chat's rate limit or one bot's silence
/// never holds up the others. Sent at least once: a sender that dies between the call and its outcome leaves the message
/// to be sent again when its lease ends.
/// </summary>
public sealed class OutboxSender(
    IServiceScopeFactory scopes,
    BotGateway gateway,
    OutboxSignal signal,
    TimeProvider time,
    ILogger<OutboxSender> logger) : BackgroundService
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    /// <summary>Calls in flight at once. They cost a socket each, not a database connection.</summary>
    public const int MaxCalls = 64;

    /// <summary>Of them, one bot's: enough for Telegram's 25 a second, and eight silent bots still leave none waiting.</summary>
    public const int MaxCallsPerBot = 8;

    /// <summary>
    /// Longer than any call can take (a group's rate limit window of a minute, then the HTTP timeout of a minute), so a
    /// message is never taken over from a sender that is alive.
    /// </summary>
    public static readonly TimeSpan Lease = TimeSpan.FromMinutes(5);

    /// <summary>A queue with this many messages older than <see cref="BehindAge"/> is behind: Sentry hears of it.</summary>
    public const int BehindCount = 10;

    public static readonly TimeSpan BehindAge = TimeSpan.FromMinutes(10);

    /// <summary>Database connections for outcomes; the claim takes one more.</summary>
    private const int MaxWriters = 3;

    private const int WriteAttempts = 5;

    private static readonly TimeSpan StopGrace = TimeSpan.FromSeconds(4);

    private static readonly TimeSpan BehindCheckInterval = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan BehindLogInterval = TimeSpan.FromHours(1);

    private readonly SemaphoreSlim _writers = new(MaxWriters);
    private readonly Lock _lock = new();
    private readonly Dictionary<long, int> _inFlight = [];
    private long _behindCheckedAt = Stopwatch.GetTimestamp();
    private long? _behindLoggedAt;

    public override void Dispose()
    {
        base.Dispose();
        _writers.Dispose();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var calls = new CancellationTokenSource();
        try
        {
            while (true)
            {
                stoppingToken.ThrowIfCancellationRequested();
                var started = Stopwatch.GetTimestamp();
                await DispatchAsync(calls.Token);
                var ended = Stopwatch.GetTimestamp();

                // A new message or a finished call wakes it; reading the queue never takes more than a fifth of the time.
                await signal.WaitAsync(PollInterval, time, stoppingToken);
                var pause = Pause(Stopwatch.GetElapsedTime(started, ended)) - Stopwatch.GetElapsedTime(ended);
                if (pause > TimeSpan.Zero)
                {
                    await Task.Delay(pause, time, stoppingToken);
                }

                await CheckBehindAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Stopping: nothing new is claimed; the calls in flight get a moment, the rest are given back.
        }

        await IdleAsync(StopGrace);
        await calls.CancelAsync();
        await IdleAsync(StopGrace);
    }

    /// <summary>Claims what is due and has a free place, and starts the calls; does not wait for them.</summary>
    private async Task DispatchAsync(CancellationToken callsToken)
    {
        Dictionary<long, int> inFlight;
        lock (_lock)
        {
            inFlight = new Dictionary<long, int>(_inFlight);
        }

        var free = MaxCalls - inFlight.Values.Sum();
        if (free <= 0)
        {
            return;
        }

        try
        {
            List<ClaimedMessage> claimed;
            await using (var scope = scopes.CreateAsyncScope())
            {
                // Not cancelled by a stop: a claim whose answer is lost would keep its messages for the whole lease.
                claimed = await OutboxQueue.ClaimAsync(
                    scope.ServiceProvider.GetRequiredService<PreppaDbContext>(),
                    time.GetUtcNow(), Lease, free, MaxCallsPerBot, inFlight, CancellationToken.None);
            }

            foreach (var message in claimed.OrderBy(message => message.Id))
            {
                Count(message.BotId, 1);
                _ = RunAsync(message, callsToken);
            }
        }
        catch (Exception exception)
        {
            logger.LogError("Outbox round failed: {ExceptionType}.", exception.GetType().Name);
        }
    }

    /// <summary>One message from its call to its written outcome. Never throws: its place is always given back.</summary>
    private async Task RunAsync(ClaimedMessage message, CancellationToken cancellationToken)
    {
        await Task.Yield();
        try
        {
            await WriteAsync(message, await SendAsync(message, cancellationToken));
        }
        catch (Exception exception)
        {
            logger.LogError("Outbox message {MessageId}: {ExceptionType}.", message.Id, exception.GetType().Name);
        }
        finally
        {
            Count(message.BotId, -1);
            signal.Notify();
        }
    }

    /// <summary>The call, without a database connection. Returns how its outcome is written.</summary>
    private async Task<Func<OutboxOutcomes, Task>> SendAsync(ClaimedMessage message, CancellationToken cancellationToken)
    {
        if (message.ExpiresAt <= time.GetUtcNow())
        {
            return outcomes => outcomes.ExpiredAsync(message, CancellationToken.None);
        }

        try
        {
            await gateway.CallOnceAsync(
                new BotTarget(message.BotId, message.CookId),
                message.ChatId,
                message.Method,
                OutboxCall.Read(message.Method, message.ChatId, message.Payload),
                cancellationToken);
            return outcomes => outcomes.SentAsync(message, CancellationToken.None);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return outcomes => outcomes.ReturnedAsync(message, CancellationToken.None);
        }
        catch (BotCallFailedException lost) when (lost.WasTaken)
        {
            // It has arrived; that its answer was lost is in bot_errors.
            return outcomes => outcomes.SentAsync(message, CancellationToken.None);
        }
        catch (Exception exception)
        {
            // Whatever it is, it is this message's trouble only.
            var failure = OutboxFailure.Of(exception);
            return outcomes => outcomes.FailedAsync(message, failure, CancellationToken.None);
        }
    }

    /// <summary>
    /// Writes the outcome, again after a short wait if the database refuses: an unwritten "sent" would send the message
    /// twice. At most <see cref="MaxWriters"/> connections, however many calls end at once.
    /// </summary>
    private async Task WriteAsync(ClaimedMessage message, Func<OutboxOutcomes, Task> write)
    {
        for (var attempt = 1; ; attempt++)
        {
            await _writers.WaitAsync(CancellationToken.None);
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await write(scope.ServiceProvider.GetRequiredService<OutboxOutcomes>());
                return;
            }
            catch (Exception exception) when (attempt < WriteAttempts)
            {
                logger.LogWarning(
                    "Outcome of outbox message {MessageId} not written ({ExceptionType}); trying again.", message.Id, exception.GetType().Name);
            }
            finally
            {
                _writers.Release();
            }

            await Task.Delay(TimeSpan.FromMilliseconds(200 * attempt * attempt), time, CancellationToken.None);
        }
    }

    private static TimeSpan Pause(TimeSpan lastRead) =>
        TimeSpan.FromMilliseconds(Math.Clamp(lastRead.TotalMilliseconds * 4, 5, 1_000));

    private void Count(long botId, int change)
    {
        lock (_lock)
        {
            var calls = _inFlight.GetValueOrDefault(botId) + change;
            if (calls == 0)
            {
                _inFlight.Remove(botId);
            }
            else
            {
                _inFlight[botId] = calls;
            }
        }
    }

    /// <summary>Waits until no call is in flight, at most <paramref name="atMost"/>.</summary>
    private async Task IdleAsync(TimeSpan atMost)
    {
        var started = Stopwatch.GetTimestamp();
        while (Stopwatch.GetElapsedTime(started) < atMost)
        {
            lock (_lock)
            {
                if (_inFlight.Count == 0)
                {
                    return;
                }
            }

            await signal.WaitAsync(TimeSpan.FromMilliseconds(100), time, CancellationToken.None);
        }
    }

    /// <summary>
    /// The owners' alerts leave through this very queue, so a queue that stands still can only be told about another way:
    /// an error in the log, which Sentry reports, at most once an hour.
    /// </summary>
    private async Task CheckBehindAsync(CancellationToken cancellationToken)
    {
        if (Stopwatch.GetElapsedTime(_behindCheckedAt) < BehindCheckInterval)
        {
            return;
        }

        _behindCheckedAt = Stopwatch.GetTimestamp();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var before = time.GetUtcNow() - BehindAge;
            var late = await scope.ServiceProvider.GetRequiredService<PreppaDbContext>().OutboxMessages
                .CountAsync(message => message.SentAt == null && message.FailedAt == null && message.CreatedAt <= before, cancellationToken);
            if (late >= BehindCount && (_behindLoggedAt is not long logged || Stopwatch.GetElapsedTime(logged) >= BehindLogInterval))
            {
                _behindLoggedAt = Stopwatch.GetTimestamp();
                logger.LogError("The outbox is behind: {Count} messages have waited for more than {Minutes} minutes.", late, BehindAge.TotalMinutes);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError("The outbox could not be checked: {ExceptionType}.", exception.GetType().Name);
        }
    }
}
