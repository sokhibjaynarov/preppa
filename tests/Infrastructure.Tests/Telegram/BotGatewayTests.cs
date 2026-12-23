using System.Diagnostics;
using System.Net.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Preppa.Infrastructure.Telegram;
using Preppa.Infrastructure.Telegram.Bots;
using Preppa.Tests.Shared;
using Telegram.Bot;

namespace Preppa.Infrastructure.Tests.Telegram;

public sealed class BotGatewayTests : IDisposable
{
    private const string PlatformToken = "123456789:platform-secret-token";
    private const string BotAToken = "1001:bot-a-secret-token";
    private const string BotBToken = "1002:bot-b-secret-token";
    private const long PlatformId = 123456789;
    private const long ChatId = 555;

    private static readonly BotTarget BotA = new(1001, CookId: 1);
    private static readonly BotTarget BotB = new(1002, CookId: 2);

    private readonly FakeTelegramApi _api = new();
    private readonly TelegramHttp _http;
    private readonly RecordingErrors _errors = new();
    private readonly BotClients _clients;

    public BotGatewayTests()
    {
        _http = new TelegramHttp(_api);
        var options = Options.Create(new TelegramOptions
        {
            PlatformBotToken = PlatformToken,
            TokenEncryptionKey = Convert.ToBase64String(new byte[32]),
        });
        _clients = new BotClients(_http, options, new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>());
    }

    [Fact]
    public async Task TooManyRequests_WaitsRetryAfterThenSucceeds()
    {
        using var gateway = Gateway();
        _api.Enqueue(BotA.BotId, "sendMessage", FakeTelegramResponse.TooManyRequests(retryAfter: 1));

        var watch = Stopwatch.StartNew();
        await SendAsync(gateway, BotA, BotAToken);

        Assert.True(watch.Elapsed >= TimeSpan.FromMilliseconds(900), $"Retried after {watch.Elapsed}.");
        Assert.Equal(2, _api.CallsTo(BotA.BotId, "sendMessage").Count);
        Assert.Empty(_errors.Recorded);
    }

    [Fact]
    public async Task TooManyRequestsOnEveryAttempt_FailsAndIsRecorded()
    {
        using var gateway = Gateway(new BotRateLimits { MaxAttempts = 2 });
        _api.Enqueue(
            BotA.BotId,
            "sendMessage",
            FakeTelegramResponse.TooManyRequests(retryAfter: 1),
            FakeTelegramResponse.TooManyRequests(retryAfter: 1));

        var failure = await Assert.ThrowsAsync<BotCallFailedException>(() => SendAsync(gateway, BotA, BotAToken));

        Assert.Equal(429, failure.ErrorCode);
        Assert.Equal(2, _api.CallsTo(BotA.BotId, "sendMessage").Count);
        var error = Assert.Single(_errors.Recorded);
        Assert.Equal((BotA, (long?)ChatId, "sendMessage", (int?)429), (error.Bot, error.ChatId, error.Method, error.ErrorCode));
    }

    [Fact]
    public async Task RetryAfterLongerThanTheLimit_FailsWithoutWaiting()
    {
        using var gateway = Gateway(new BotRateLimits { MaxRetryAfter = TimeSpan.FromSeconds(5) });
        _api.Enqueue(BotA.BotId, "sendMessage", FakeTelegramResponse.TooManyRequests(retryAfter: 600));

        var watch = Stopwatch.StartNew();
        var failure = await Assert.ThrowsAsync<BotCallFailedException>(() => SendAsync(gateway, BotA, BotAToken));

        Assert.Equal(429, failure.ErrorCode);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5));
        Assert.Single(_api.CallsTo(BotA.BotId, "sendMessage"));
    }

    [Fact]
    public async Task CallOnce_TooManyRequests_ThrowsAtOnceWithRetryAfter_AndIsNotAnError()
    {
        // The outbox puts the message off itself: waiting here would keep one of its places busy.
        using var gateway = Gateway();
        _api.Enqueue(PlatformId, "sendMessage", FakeTelegramResponse.TooManyRequests(retryAfter: 30));

        var watch = Stopwatch.StartNew();
        var failure = await Assert.ThrowsAsync<BotCallFailedException>(() => SendOnceAsync(gateway));

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"Waited {watch.Elapsed}.");
        Assert.Equal((429, TimeSpan.FromSeconds(30)), (failure.ErrorCode, failure.RetryAfter));
        Assert.Single(_api.CallsTo(PlatformId, "sendMessage"));
        Assert.Empty(_errors.Recorded);
    }

    [Fact]
    public async Task CallOnce_RetryAfterBeyondTheLimit_IsRecorded()
    {
        using var gateway = Gateway(new BotRateLimits { MaxRetryAfter = TimeSpan.FromSeconds(5) });
        _api.Enqueue(PlatformId, "sendMessage", FakeTelegramResponse.TooManyRequests(retryAfter: 600));

        var failure = await Assert.ThrowsAsync<BotCallFailedException>(() => SendOnceAsync(gateway));

        Assert.Equal(TimeSpan.FromSeconds(600), failure.RetryAfter);
        Assert.Equal(429, Assert.Single(_errors.Recorded).ErrorCode);
    }

    [Fact]
    public async Task BotWaitingOnTooManyRequests_DoesNotHoldUpAnotherBot()
    {
        using var gateway = Gateway();
        _api.Enqueue(BotA.BotId, "sendMessage", FakeTelegramResponse.TooManyRequests(retryAfter: 2));

        var waiting = SendAsync(gateway, BotA, BotAToken);
        await _api.WaitForAsync(call => call.BotId == BotA.BotId);

        var watch = Stopwatch.StartNew();
        await SendAsync(gateway, BotB, BotBToken);

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"Bot B waited {watch.Elapsed}.");
        Assert.False(waiting.IsCompleted);
        await waiting;
    }

    [Fact]
    public async Task FullBotQueue_DoesNotHoldUpAnotherBot()
    {
        using var gateway = Gateway(new BotRateLimits { PerBotPerSecond = 1 });

        // Ten seconds of messages for bot A: its queue is still full when bot B's one message is out, however slow the
        // machine is.
        var queued = Enumerable.Range(1, 11).Select(chat => SendAsync(gateway, BotA, BotAToken, chatId: chat)).ToList();
        await SendAsync(gateway, BotB, BotBToken, chatId: 100);

        Assert.False(queued[^1].IsCompleted);
        Assert.Single(_api.Calls, call => call.Field("chat_id") == "100");
    }

    [Fact]
    public async Task GroupLimit_QueuesTheExtraMessage()
    {
        using var gateway = Gateway(new BotRateLimits { PerGroupPerMinute = 2 });
        const long group = -100_123;

        await SendAsync(gateway, BotA, BotAToken, group);
        await SendAsync(gateway, BotA, BotAToken, group);
        var third = SendAsync(gateway, BotA, BotAToken, group);
        await SendAsync(gateway, BotA, BotAToken, chatId: -100_456);

        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.False(third.IsCompleted);
        Assert.Equal(2, _api.Calls.Count(call => call.Field("chat_id") == "-100123"));
    }

    [Fact]
    public async Task TelegramError_IsRecordedAndThrownWithoutTheToken()
    {
        using var gateway = Gateway();
        _api.Enqueue(BotA.BotId, "sendMessage", FakeTelegramResponse.Error(403, "Forbidden: bot was blocked by the user"));

        var failure = await Assert.ThrowsAsync<BotCallFailedException>(() => SendAsync(gateway, BotA, BotAToken));

        Assert.Equal(403, failure.ErrorCode);
        var error = Assert.Single(_errors.Recorded);
        Assert.Equal("Forbidden: bot was blocked by the user", error.Description);
        AssertNoToken(failure.ToString(), error.Description);
    }

    [Fact]
    public async Task NetworkFailure_IsRecordedWithoutTheUrlOrToken()
    {
        using var gateway = Gateway();
        _api.On(BotA.BotId, "sendMessage", call => throw new HttpRequestException($"Failed: https://api.telegram.org/bot{call.Token}/sendMessage"));

        var failure = await Assert.ThrowsAsync<BotCallFailedException>(() => SendAsync(gateway, BotA, BotAToken));

        Assert.Null(failure.ErrorCode);
        var error = Assert.Single(_errors.Recorded);
        AssertNoToken(failure.ToString(), failure.Description, error.Description);
    }

    public enum Loss
    {
        /// <summary>The connection breaks in the middle of the answer.</summary>
        CutOff,

        /// <summary>The rest of the answer does not come, and the caller stops waiting.</summary>
        Stopped,

        /// <summary>The answer is whole, but nothing this version of the library knows.</summary>
        Unreadable,
    }

    /// <summary>A 2xx means that Telegram did it, whatever became of the rest of the answer: nobody may ask again.</summary>
    [Theory]
    [InlineData(Loss.CutOff)]
    [InlineData(Loss.Stopped)]
    [InlineData(Loss.Unreadable)]
    public async Task AnswerLostAfterThe200_SaysThatTelegramTookTheCall(Loss loss)
    {
        using var gateway = Gateway();
        using var stop = new CancellationTokenSource();
        var answer = FakeTelegramResponse.Ok("not a message");
        _api.Enqueue(PlatformId, "sendMessage", loss == Loss.Unreadable ? answer : answer.CutOff(stalled: loss == Loss.Stopped));

        var call = SendOnceAsync(gateway, stop.Token);
        await _api.WaitForAsync(sent => sent.BotId == PlatformId);
        if (loss == Loss.Stopped)
        {
            stop.CancelAfter(TimeSpan.FromMilliseconds(200));
        }

        var failure = await Assert.ThrowsAsync<BotCallFailedException>(() => call);
        Assert.True(failure.WasTaken);
        Assert.Equal(200, Assert.Single(_errors.Recorded).ErrorCode);
    }

    [Fact]
    public async Task RefusalWhoseReasonIsLost_IsNoAnswer()
    {
        using var gateway = Gateway();
        _api.Enqueue(PlatformId, "sendMessage", FakeTelegramResponse.Error(502, "Bad Gateway").CutOff());

        var failure = await Assert.ThrowsAsync<BotCallFailedException>(() => SendOnceAsync(gateway));

        Assert.False(failure.WasTaken);
        Assert.Null(failure.ErrorCode);
    }

    [Fact]
    public async Task UnauthorizedToken_IsReported()
    {
        using var gateway = Gateway();
        _api.Enqueue(BotA.BotId, "getMe", FakeTelegramResponse.Error(401, "Unauthorized"));

        var failure = await Assert.ThrowsAsync<BotCallFailedException>(() => gateway.CallAsync(
            _clients.Create(BotAToken), BotA, null, "getMe", (client, token) => client.GetMe(token), TestContext.Current.CancellationToken));

        Assert.True(failure.IsUnauthorized);
    }

    [Fact]
    public void PlatformWebhookSecret_IsStableAllowedAndKeyBound()
    {
        var key1 = Convert.ToBase64String(Enumerable.Range(0, 32).Select(i => (byte)i).ToArray());
        var key2 = Convert.ToBase64String(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray());
        using var gateway = Gateway();

        string Secret(string key) => new PlatformBot(
            _clients,
            gateway,
            Options.Create(new TelegramOptions { PlatformBotToken = PlatformToken, TokenEncryptionKey = key })).WebhookSecret;

        var secret = Secret(key1);
        Assert.Equal(secret, Secret(key1));
        Assert.NotEqual(secret, Secret(key2));
        Assert.Matches("^[A-Za-z0-9_-]{43}$", secret);
        Assert.DoesNotContain("platform-secret-token", secret, StringComparison.Ordinal);
    }

    public void Dispose()
    {
        _http.Dispose();
        _api.Dispose();
    }

    private BotGateway Gateway(BotRateLimits? limits = null) =>
        new(_clients, _errors, TimeProvider.System, NullLogger<BotGateway>.Instance, limits ?? new BotRateLimits());

    private Task SendAsync(BotGateway gateway, BotTarget bot, string token, long chatId = ChatId) =>
        gateway.CallAsync(
            _clients.Create(token),
            bot,
            chatId,
            "sendMessage",
            (client, cancellationToken) => client.SendMessage(chatId, "hi", cancellationToken: cancellationToken),
            TestContext.Current.CancellationToken);

    private Task SendOnceAsync(BotGateway gateway, CancellationToken? stop = null) =>
        gateway.CallOnceAsync(
            _clients.PlatformTarget,
            ChatId,
            "sendMessage",
            (client, cancellationToken) => client.SendMessage(ChatId, "hi", cancellationToken: cancellationToken),
            stop ?? TestContext.Current.CancellationToken);

    private static void AssertNoToken(params string?[] texts)
    {
        foreach (var text in texts)
        {
            Assert.DoesNotContain("bot-a-secret-token", text ?? "", StringComparison.Ordinal);
            Assert.DoesNotContain("api.telegram.org", text ?? "", StringComparison.Ordinal);
        }
    }

    private sealed class RecordingErrors : IBotErrorRecorder
    {
        private readonly List<(BotTarget Bot, long? ChatId, string Method, int? ErrorCode, string? Description)> _recorded = [];

        public IReadOnlyList<(BotTarget Bot, long? ChatId, string Method, int? ErrorCode, string? Description)> Recorded
        {
            get
            {
                lock (_recorded)
                {
                    return [.. _recorded];
                }
            }
        }

        public Task RecordAsync(BotTarget bot, long? chatId, string method, int? errorCode, string? description)
        {
            lock (_recorded)
            {
                _recorded.Add((bot, chatId, method, errorCode, description));
            }

            return Task.CompletedTask;
        }
    }
}
