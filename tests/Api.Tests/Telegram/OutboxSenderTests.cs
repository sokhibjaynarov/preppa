using System.Diagnostics;
using System.Globalization;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Telegram;
using Preppa.Api.Telegram.Outbox;
using Preppa.Api.Tests.Seed;
using Preppa.Domain.Platform;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Tests.Shared;

namespace Preppa.Api.Tests.Telegram;

/// <summary>
/// The outbox sender under trouble (audit 2026-12-22): a slow or silent Telegram, a broken message, a limited chat, a
/// long outage, a long queue. Each test starts its own sender on a database of its own (<see cref="IsolatedApi"/>).
/// </summary>
public sealed class OutboxSenderTests(IsolatedApi api) : IClassFixture<IsolatedApi>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- a slow Telegram must not stop the API ----

    [Fact]
    public async Task SilentTelegram_HoldsNoDatabaseConnection_AndEachMessageStillGoesOnce()
    {
        var chats = await ChatsAsync(bots: 5, perBot: 8);
        var holds = chats.Select(Hold).ToList();
        await using var sender = await StartAsync();
        await QueueAsync(chats);
        await UntilAsync(() => chats.Count(chat => Calls(chat) > 0) >= IsolatedApi.PoolSize, "the first calls");

        Assert.Equal(0, await api.OpenTransactionsAsync());
        using var client = api.Factory.CreateClient();
        var watch = Stopwatch.StartNew();
        using var ready = await client.GetAsync(new Uri("/health/ready", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), $"/health/ready took {watch.Elapsed}.");

        holds.ForEach(hold => hold.TrySetResult(null));
        await DrainedAsync(chats);
        Assert.All(chats, chat => Assert.Equal(1, Calls(chat)));
    }

    [Fact]
    public async Task TelegramRefusesManyAtOnce_TheApiStillAnswers()
    {
        // Recording each failure takes a connection of its own: with one held per call the pool used to lock up.
        var chats = await ChatsAsync(bots: 5, perBot: 8);
        foreach (var chat in chats)
        {
            api.Telegram.Enqueue(chat.BotId, "sendMessage", call => call.Field("chat_id") == Text(chat.ChatId), FakeTelegramResponse.Error(500, "Internal Server Error"));
        }

        await using var sender = await StartAsync();
        await QueueAsync(chats);
        using var client = api.Factory.CreateClient();
        var watch = Stopwatch.StartNew();
        using var ready = await client.GetAsync(new Uri("/health/ready", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), $"/health/ready took {watch.Elapsed}.");

        await DrainedAsync(chats);
        Assert.All(chats, chat => Assert.Equal(2, Calls(chat)));
    }

    // ---- one bad message ----

    [Fact]
    public async Task BrokenBotToken_OthersGoOnce_TheBrokenOneWaitsForItsRetry()
    {
        var broken = Assert.Single(await ChatsAsync(bots: 1, perBot: 1));
        await api.WithDbAsync(db => db.CookBots.IgnoreQueryFilters([TenantFilter.Name]).Where(bot => bot.BotId == broken.BotId)
            .ExecuteUpdateAsync(set => set.SetProperty(bot => bot.TokenEncrypted, new byte[] { 1, 2, 3, 4 }), Ct));
        var chats = await ChatsAsync(bots: 2, perBot: 5);

        await using var sender = await StartAsync();
        await QueueAsync([broken, .. chats]);
        await DrainedAsync(chats);
        await UntilAsync(async () => (await RowAsync(broken)).Attempts >= 2, "the broken message's second attempt");

        Assert.All(chats, chat => Assert.Equal(1, Calls(chat)));
        var row = await RowAsync(broken);
        Assert.Null(row.SentAt);
        Assert.Null(row.FailedAt);
        Assert.False(string.IsNullOrWhiteSpace(row.LastError));
    }

    [Fact]
    public async Task UnreadablePayload_FailsAtOnce_AndTheChatsLineGoesOn()
    {
        var chat = Assert.Single(await ChatsAsync(bots: 1, perBot: 1));
        await api.WithDbAsync(async db =>
        {
            db.OutboxMessages.Add(Row(chat, payload: "{\"caption\":\"no text\"}"));
            return await db.SaveChangesAsync(Ct);
        });

        await using var sender = await StartAsync();
        await QueueAsync([chat]);
        await DrainedAsync([chat]);

        var rows = await RowsAsync(chat);
        Assert.NotNull(rows[0].FailedAt);
        Assert.NotNull(rows[1].SentAt);
        Assert.Equal(1, Calls(chat));
    }

    /// <summary>HTTP 200, but the answer is cut off, or is nothing the library can read: the person has the message.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TakenButTheAnswerIsLost_CountsAsSent_AndTheChatsLineGoesOn(bool cutOff)
    {
        var chat = Assert.Single(await ChatsAsync(bots: 1, perBot: 1));
        var answer = FakeTelegramResponse.Ok("not a message");
        api.Telegram.Enqueue(chat.BotId, "sendMessage", cutOff ? answer.CutOff() : answer);

        await using var sender = await StartAsync();
        await QueueAsync([chat, chat]);
        await DrainedAsync([chat]);

        Assert.Equal(["Xabar 1", "Xabar 2"], api.Telegram.CallsTo(chat.BotId, "sendMessage").Select(call => call.Field("text")));
        Assert.All(await RowsAsync(chat), row => Assert.NotNull(row.SentAt));
        var error = await api.WithDbAsync(db => db.BotErrors.IgnoreQueryFilters([TenantFilter.Name]).SingleAsync(row => row.BotId == chat.BotId, Ct));
        Assert.Equal(200, error.ErrorCode); // the owner sees in Monitoring that answers get lost
    }

    // ---- one limited chat or silent bot must not hold up the others ----

    [Fact]
    public async Task LimitedChat_DoesNotDelayAnotherBot()
    {
        var chats = await ChatsAsync(bots: 2, perBot: 1);
        var (limited, other) = (chats[0], chats[1]);
        api.Telegram.Enqueue(limited.BotId, "sendMessage", FakeTelegramResponse.TooManyRequests(retryAfter: 20));

        await using var sender = await StartAsync();
        await QueueAsync([limited]);
        await UntilAsync(() => Calls(limited) == 1, "the limited call");
        var watch = Stopwatch.StartNew();
        await QueueAsync([other]);
        await DrainedAsync([other]);

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), $"The other bot's message waited {watch.Elapsed}.");
        await UntilAsync(async () => (await RowAsync(limited)).Attempts == 1, "the limited message put off");
        var row = await RowAsync(limited);
        Assert.InRange(row.NextAttemptAt - DateTimeOffset.UtcNow, TimeSpan.FromSeconds(12), TimeSpan.FromSeconds(21));
        Assert.Null(row.FailedAt);
        Assert.Equal(1, Calls(limited));
    }

    [Fact]
    public async Task SilentBot_LeavesRoomForAnotherBot()
    {
        var silent = await ChatsAsync(bots: 1, perBot: 100);
        var other = Assert.Single(await ChatsAsync(bots: 1, perBot: 1));
        var holds = silent.Select(Hold).ToList();

        await using var sender = await StartAsync();
        await QueueAsync(silent);
        await UntilAsync(() => silent.Any(chat => Calls(chat) > 0), "the silent bot's calls");
        var watch = Stopwatch.StartNew();
        await QueueAsync([other]);
        await DrainedAsync([other]);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), $"The other bot's message waited {watch.Elapsed}.");

        holds.ForEach(hold => hold.TrySetResult(null));
        await DrainedAsync(silent);
        Assert.All(silent, chat => Assert.Equal(1, Calls(chat)));
    }

    [Fact]
    public async Task OneChatsMessages_GoInOrder_WithoutWaitingForThePoll()
    {
        var chat = Assert.Single(await ChatsAsync(bots: 1, perBot: 1));
        await using var sender = await StartAsync();
        var watch = Stopwatch.StartNew();
        await QueueAsync([.. Enumerable.Repeat(chat, 10)]);
        await DrainedAsync([chat]);

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"Ten messages took {watch.Elapsed}.");
        var texts = api.Telegram.CallsTo(chat.BotId, "sendMessage").Select(call => call.Field("text")).ToList();
        Assert.Equal([.. Enumerable.Range(1, 10).Select(number => $"Xabar {number}")], texts);
    }

    // ---- a long outage ----

    [Fact]
    public async Task NoAnswerForLong_IsNeverGivenUpAfterTenAttempts()
    {
        var chat = Assert.Single(await ChatsAsync(bots: 1, perBot: 1));
        api.Telegram.Enqueue(chat.BotId, "sendMessage", FakeTelegramResponse.Error(502, "Bad Gateway"));
        await api.WithDbAsync(async db =>
        {
            db.OutboxMessages.Add(Row(chat, attempts: 25, createdAt: DateTimeOffset.UtcNow.AddHours(-5)));
            return await db.SaveChangesAsync(Ct);
        });

        await using var sender = await StartAsync();
        await UntilAsync(async () => (await RowAsync(chat)).Attempts == 26, "one more failed attempt");
        var row = await RowAsync(chat);
        Assert.Null(row.FailedAt);
        Assert.InRange(row.NextAttemptAt - DateTimeOffset.UtcNow, TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(5));

        // Telegram is back: it goes out.
        await DueNowAsync(chat);
        await DrainedAsync([chat]);
        Assert.NotNull((await RowAsync(chat)).SentAt);
    }

    [Fact]
    public async Task MessageOlderThanTheLimit_FailsForGood_AndTheOwnersHearOnceInSixHours()
    {
        var owner = await ApiSeed.SeedAdminAsync(api.Services, Domain.Users.AdminRole.Owner);
        var platform = new Chat(TelegramUpdates.PlatformBotId(api.Services), owner.TelegramId);
        var chats = await ChatsAsync(bots: 1, perBot: 2);
        foreach (var chat in chats)
        {
            api.Telegram.Enqueue(chat.BotId, "sendMessage", FakeTelegramResponse.Error(502, "Bad Gateway"));
        }

        await api.WithDbAsync(async db =>
        {
            db.OutboxMessages.AddRange(chats.Select(chat => Row(chat, attempts: 150, createdAt: DateTimeOffset.UtcNow - OutboxOutcomes.MaxAge)));
            return await db.SaveChangesAsync(Ct);
        });

        await using var sender = await StartAsync();
        await DrainedAsync([.. chats, platform]);

        Assert.All(chats, chat => Assert.Equal(1, Calls(chat)));
        Assert.All(await Task.WhenAll(chats.Select(RowAsync)), row => Assert.NotNull(row.FailedAt));
        var alert = Assert.Single(api.Telegram.CallsTo(platform.BotId, "sendMessage"), call => call.Field("chat_id") == Text(owner.TelegramId));
        Assert.Contains("12 soat", alert.Field("text"), StringComparison.Ordinal);
        await api.WithDbAsync(db => db.AdminUsers.Where(row => row.UserId == owner.UserId).ExecuteDeleteAsync(Ct));
    }

    [Fact]
    public async Task MessageWithADeadline_IsNotSentAfterIt()
    {
        var chat = Assert.Single(await ChatsAsync(bots: 1, perBot: 1));
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var outbox = scope.ServiceProvider.GetRequiredService<BotOutbox>();
            outbox.Send(chat.BotId, chat.ChatId, "Kech qolgan eslatma", expiresAt: DateTimeOffset.UtcNow.AddSeconds(-1));
            outbox.Send(chat.BotId, chat.ChatId, "Hali vaqti bor", expiresAt: DateTimeOffset.UtcNow.AddMinutes(10));
            await scope.ServiceProvider.GetRequiredService<PreppaDbContext>().SaveChangesAsync(Ct);
        }

        await using var sender = await StartAsync();
        await DrainedAsync([chat]);

        Assert.Equal(["Hali vaqti bor"], api.Telegram.CallsTo(chat.BotId, "sendMessage").Select(call => call.Field("text")));
        var rows = await RowsAsync(chat);
        Assert.NotNull(rows[0].FailedAt);
        Assert.StartsWith("expired", rows[0].LastError, StringComparison.Ordinal);
        Assert.NotNull(rows[1].SentAt);
    }

    // ---- a long queue ----

    [Fact]
    public async Task TwentyThousandPending_ANewMessageStillGoesAtOnce()
    {
        var silent = Assert.Single(await ChatsAsync(bots: 1, perBot: 1));
        var other = Assert.Single(await ChatsAsync(bots: 1, perBot: 1));
        var release = new TaskCompletionSource();
        api.Telegram.On(silent.BotId, "sendMessage", _ =>
        {
            release.Task.Wait(TimeSpan.FromSeconds(30));
            return FakeTelegramResponse.Error(400, "Bad Request: chat not found");
        });
        await api.WithDbAsync(db => db.Database.ExecuteSqlAsync(
            $$$"""
            INSERT INTO outbox_messages (bot_id, chat_id, method, payload, attempts, next_attempt_at, created_at)
            SELECT {{{silent.BotId}}}, 900000000 + n, 'sendMessage', '{"text":"x"}'::jsonb, 0, now(), now() FROM generate_series(1, 20000) AS n
            """, Ct));

        try
        {
            await using var sender = await StartAsync();
            await QueueAsync([other]);
            var watch = Stopwatch.StartNew();
            await DrainedAsync([other]);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), $"The new message waited {watch.Elapsed}.");
            release.SetResult();
        }
        finally
        {
            release.TrySetResult();
            await api.WithDbAsync(db => db.OutboxMessages.Where(row => row.BotId == silent.BotId).ExecuteDeleteAsync(Ct));
        }
    }

    [Fact]
    public async Task StatisticsTakenWhileEveryMessageWasOnItsWay_AClaimIsStillFast()
    {
        // PostgreSQL then expects next to nothing to be due, and worked the queue's order out again for every message.
        var chat = Assert.Single(await ChatsAsync(bots: 1, perBot: 1));
        var now = DateTimeOffset.UtcNow;
        Task<int> DueAsync(DateTimeOffset at) => api.WithDbAsync(db => db.OutboxMessages.Where(row => row.BotId == chat.BotId)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.NextAttemptAt, at), Ct));
        try
        {
            await api.WithDbAsync(db => db.Database.ExecuteSqlAsync(
                $$$"""
                INSERT INTO outbox_messages (bot_id, chat_id, method, payload, attempts, next_attempt_at, created_at)
                SELECT {{{chat.BotId}}}, 900000000 + n, 'sendMessage', '{"text":"x"}'::jsonb, 0, now(), now() FROM generate_series(1, 5000) AS n
                """, Ct));
            await DueAsync(now.AddMinutes(1));
            await api.WithDbAsync(db => db.Database.ExecuteSqlAsync($"ANALYZE outbox_messages", Ct));
            await DueAsync(now.AddMinutes(-1));

            var watch = Stopwatch.StartNew();
            var claimed = await api.WithDbAsync(db => OutboxQueue.ClaimAsync(db, now, TimeSpan.FromMinutes(1), limit: 50, perBot: 20, new Dictionary<long, int>(), Ct));

            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"The claim took {watch.Elapsed}.");
            Assert.Equal(20, claimed.Count);
        }
        finally
        {
            await api.WithDbAsync(db => db.OutboxMessages.Where(row => row.BotId == chat.BotId).ExecuteDeleteAsync(Ct));
            await api.WithDbAsync(db => db.Database.ExecuteSqlAsync($"ANALYZE outbox_messages", Ct));
        }
    }

    // ---- never twice, never lost ----

    [Fact]
    public async Task TwoSenders_SendEachMessageOnce()
    {
        var chats = await ChatsAsync(bots: 6, perBot: 10);
        await QueueAsync(chats);
        await using var first = await StartAsync();
        await using var second = await StartAsync();
        await QueueAsync(chats);
        await DrainedAsync(chats);

        Assert.All(chats, chat => Assert.Equal(2, Calls(chat)));
    }

    [Fact]
    public async Task Stopping_GivesTheMessageInFlightBack()
    {
        var chat = Assert.Single(await ChatsAsync(bots: 1, perBot: 1));
        var hold = Hold(chat);
        var sender = await StartAsync();
        await QueueAsync([chat]);
        await UntilAsync(() => Calls(chat) == 1, "the call");

        await sender.DisposeAsync();
        var row = await RowAsync(chat);
        Assert.Null(row.SentAt);
        Assert.Null(row.FailedAt);
        Assert.True(row.NextAttemptAt <= DateTimeOffset.UtcNow, $"The message stays claimed until {row.NextAttemptAt:O}.");
        hold.TrySetResult(null);

        await using var next = await StartAsync();
        await DrainedAsync([chat]);
        Assert.NotNull((await RowAsync(chat)).SentAt);
    }

    // ---- helpers ----

    private sealed record Chat(long BotId, long ChatId);

    private sealed class RunningSender(OutboxSender sender) : IAsyncDisposable
    {
        private bool _stopped;

        public async ValueTask DisposeAsync()
        {
            if (!_stopped)
            {
                _stopped = true;
                await sender.StopAsync(CancellationToken.None);
                sender.Dispose();
            }
        }
    }

    private async Task<RunningSender> StartAsync()
    {
        var sender = ActivatorUtilities.CreateInstance<OutboxSender>(api.Services);
        await sender.StartAsync(Ct);
        return new RunningSender(sender);
    }

    /// <summary>Private chats of <paramref name="bots"/> new cook bots.</summary>
    private async Task<List<Chat>> ChatsAsync(int bots, int perBot)
    {
        var chats = new List<Chat>();
        for (var bot = 0; bot < bots; bot++)
        {
            var cook = await ApiSeed.SeedCookAsync(api.Services);
            chats.AddRange(Enumerable.Range(0, perBot).Select(_ => new Chat(cook.BotId, ApiSeed.NextTelegramId())));
        }

        return chats;
    }

    private async Task QueueAsync(IReadOnlyList<Chat> chats)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var outbox = scope.ServiceProvider.GetRequiredService<BotOutbox>();
        for (var i = 0; i < chats.Count; i++)
        {
            outbox.Send(chats[i].BotId, chats[i].ChatId, $"Xabar {i + 1}");
        }

        await scope.ServiceProvider.GetRequiredService<PreppaDbContext>().SaveChangesAsync(Ct);
        scope.ServiceProvider.GetRequiredService<AfterCommit>().Run();
    }

    private static OutboxMessage Row(Chat chat, string payload = "{\"text\":\"Xabar\"}", int attempts = 0, DateTimeOffset? createdAt = null) => new()
    {
        BotId = chat.BotId,
        ChatId = chat.ChatId,
        Method = BotOutbox.SendMessage,
        Payload = payload,
        Attempts = attempts,
        NextAttemptAt = DateTimeOffset.UtcNow,
        CreatedAt = createdAt ?? DateTimeOffset.UtcNow,
    };

    private TaskCompletionSource<FakeTelegramResponse?> Hold(Chat chat) =>
        api.Telegram.Hold(chat.BotId, "sendMessage", call => call.Field("chat_id") == Text(chat.ChatId));

    private int Calls(Chat chat) =>
        api.Telegram.CallsTo(chat.BotId, "sendMessage").Count(call => call.Field("chat_id") == Text(chat.ChatId));

    private static string Text(long id) => id.ToString(CultureInfo.InvariantCulture);

    private Task<List<OutboxMessage>> RowsAsync(Chat chat) =>
        api.WithDbAsync(db => db.OutboxMessages.AsNoTracking()
            .Where(row => row.BotId == chat.BotId && row.ChatId == chat.ChatId).OrderBy(row => row.Id).ToListAsync(Ct));

    private async Task<OutboxMessage> RowAsync(Chat chat) => Assert.Single(await RowsAsync(chat));

    private Task<int> DueNowAsync(Chat chat) =>
        api.WithDbAsync(db => db.OutboxMessages.Where(row => row.BotId == chat.BotId && row.ChatId == chat.ChatId)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.NextAttemptAt, DateTimeOffset.UtcNow), Ct));

    private async Task DrainedAsync(IReadOnlyList<Chat> chats)
    {
        var ids = chats.Select(chat => chat.ChatId).ToList();
        await UntilAsync(
            async () => !await api.WithDbAsync(db => db.OutboxMessages.AnyAsync(
                row => ids.Contains(row.ChatId) && row.SentAt == null && row.FailedAt == null, Ct)),
            "an empty queue");
    }

    private static Task UntilAsync(Func<bool> done, string what) => UntilAsync(() => Task.FromResult(done()), what);

    private static async Task UntilAsync(Func<Task<bool>> done, string what)
    {
        var deadline = Stopwatch.StartNew();
        while (!await done())
        {
            Assert.True(deadline.Elapsed < TimeSpan.FromSeconds(15), $"Timed out waiting for {what}.");
            await Task.Delay(25, Ct);
        }
    }
}
