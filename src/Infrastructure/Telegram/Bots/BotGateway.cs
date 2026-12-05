using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.Extensions.Logging;
using Telegram.Bot;
using Telegram.Bot.Exceptions;

namespace Oshpazim.Infrastructure.Telegram.Bots;

/// <summary>
/// Every Bot API call goes through here (SPEC "Texnik qoidalar"): a queue per bot (token bucket) and per chat
/// (groups: per minute; private chats: about one a second), so one busy bot never holds up another. A 429 waits
/// <c>retry_after</c> and retries; any other failure goes to <c>bot_errors</c> and throws
/// <see cref="BotCallFailedException"/>. Logs name the bot, chat and method, never a token or a URL.
/// </summary>
public sealed class BotGateway : IDisposable
{
    private const int GroupWindowSegments = 6;

    private readonly BotClients _clients;
    private readonly IBotErrorRecorder _errors;
    private readonly TimeProvider _time;
    private readonly ILogger<BotGateway> _logger;
    private readonly BotRateLimits _limits;
    private readonly PartitionedRateLimiter<long> _botLimiter;
    private readonly PartitionedRateLimiter<(long BotId, long ChatId)> _chatLimiter;

    public BotGateway(
        BotClients clients,
        IBotErrorRecorder errors,
        TimeProvider time,
        ILogger<BotGateway> logger,
        BotRateLimits limits)
    {
        _clients = clients;
        _errors = errors;
        _time = time;
        _logger = logger;
        _limits = limits;

        _botLimiter = PartitionedRateLimiter.Create<long, long>(botId => RateLimitPartition.GetTokenBucketLimiter(
            botId,
            _ => new TokenBucketRateLimiterOptions
            {
                TokenLimit = limits.PerBotPerSecond,
                TokensPerPeriod = limits.PerBotPerSecond,
                ReplenishmentPeriod = TimeSpan.FromSeconds(1),
                QueueLimit = limits.QueueLimit,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                AutoReplenishment = true,
            }));

        // Group and supergroup ids are negative; private chats (users) are positive.
        _chatLimiter = PartitionedRateLimiter.Create<(long BotId, long ChatId), (long, long)>(key => key.ChatId < 0
            ? RateLimitPartition.GetSlidingWindowLimiter(key, _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = limits.PerGroupPerMinute,
                Window = TimeSpan.FromMinutes(1),
                SegmentsPerWindow = GroupWindowSegments,
                QueueLimit = limits.QueueLimit,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                AutoReplenishment = true,
            })
            : RateLimitPartition.GetTokenBucketLimiter(key, _ => new TokenBucketRateLimiterOptions
            {
                TokenLimit = limits.PrivateChatBurst,
                TokensPerPeriod = limits.PerPrivateChatPerSecond,
                ReplenishmentPeriod = TimeSpan.FromSeconds(1),
                QueueLimit = limits.QueueLimit,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                AutoReplenishment = true,
            }));
    }

    /// <summary>Call as a stored bot: the platform bot or a cook bot in <c>cook_bots</c>.</summary>
    /// <exception cref="BotCallFailedException">Telegram refused the call, or no answer came back.</exception>
    /// <exception cref="BotNotFoundException">The bot is not in <c>cook_bots</c>.</exception>
    public async Task<T> CallAsync<T>(
        BotTarget bot,
        long? chatId,
        string method,
        Func<ITelegramBotClient, CancellationToken, Task<T>> call,
        CancellationToken cancellationToken)
    {
        var client = await _clients.GetAsync(bot.BotId, cancellationToken);
        return await CallAsync(client, bot, chatId, method, call, cancellationToken);
    }

    /// <inheritdoc cref="CallAsync{T}(BotTarget, long?, string, Func{ITelegramBotClient, CancellationToken, Task{T}}, CancellationToken)"/>
    public Task CallAsync(
        BotTarget bot,
        long? chatId,
        string method,
        Func<ITelegramBotClient, CancellationToken, Task> call,
        CancellationToken cancellationToken) =>
        CallAsync(bot, chatId, method, async (client, token) =>
        {
            await call(client, token);
            return true;
        }, cancellationToken);

    /// <summary>Call with a given client: a token just fetched and not stored (or cached) yet.</summary>
    /// <exception cref="BotCallFailedException">Telegram refused the call, or no answer came back.</exception>
    public async Task<T> CallAsync<T>(
        ITelegramBotClient client,
        BotTarget bot,
        long? chatId,
        string method,
        Func<ITelegramBotClient, CancellationToken, Task<T>> call,
        CancellationToken cancellationToken)
    {
        using var botLease = await AcquireAsync(_botLimiter, bot.BotId, bot, chatId, method, cancellationToken);
        using var chatLease = chatId is long chat
            ? await AcquireAsync(_chatLimiter, (bot.BotId, chat), bot, chatId, method, cancellationToken)
            : null;

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await call(client, cancellationToken);
            }
            catch (ApiRequestException exception) when (exception.ErrorCode == 429)
            {
                var retryAfter = TimeSpan.FromSeconds(Math.Max(1, exception.Parameters?.RetryAfter ?? 1));
                if (attempt >= _limits.MaxAttempts || retryAfter > _limits.MaxRetryAfter)
                {
                    throw await FailAsync(bot, chatId, method, 429, exception.Message, retryAfter);
                }

                _logger.LogWarning(
                    "Telegram {Method} of bot {BotId} (chat {ChatId}) hit 429; retrying after {RetryAfterSeconds} s (attempt {Attempt}).",
                    method,
                    bot.BotId,
                    chatId,
                    retryAfter.TotalSeconds,
                    attempt);
                await Task.Delay(retryAfter, _time, cancellationToken);
            }
            catch (ApiRequestException exception)
            {
                throw await FailAsync(bot, chatId, method, exception.ErrorCode, exception.Message);
            }
            catch (RequestException exception)
            {
                // No answer from Telegram (network, timeout, unreadable HTTP): its text is not recorded.
                throw await FailAsync(
                    bot, chatId, method, (int?)exception.HttpStatusCode, "request failed: " + exception.GetType().Name);
            }
            catch (JsonException)
            {
                // An answer this Telegram.Bot version cannot read (a changed Bot API type).
                throw await FailAsync(bot, chatId, method, errorCode: null, "unreadable response");
            }
        }
    }

    public void Dispose()
    {
        _botLimiter.Dispose();
        _chatLimiter.Dispose();
    }

    private async Task<RateLimitLease> AcquireAsync<TKey>(
        PartitionedRateLimiter<TKey> limiter,
        TKey key,
        BotTarget bot,
        long? chatId,
        string method,
        CancellationToken cancellationToken)
    {
        var lease = await limiter.AcquireAsync(key, 1, cancellationToken);
        if (lease.IsAcquired)
        {
            return lease;
        }

        lease.Dispose();
        throw await FailAsync(bot, chatId, method, errorCode: null, "send queue is full");
    }

    private async Task<BotCallFailedException> FailAsync(
        BotTarget bot, long? chatId, string method, int? errorCode, string? description, TimeSpan? retryAfter = null)
    {
        _logger.LogWarning(
            "Telegram {Method} of bot {BotId} (chat {ChatId}) failed with error code {ErrorCode}.",
            method,
            bot.BotId,
            chatId,
            errorCode);
        await _errors.RecordAsync(bot, chatId, method, errorCode, description);
        return new BotCallFailedException(method, errorCode, description, retryAfter);
    }
}
