using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Telegram.Outbox;
using Preppa.Api.Tests.Owner;
using Preppa.Domain.Platform;
using Preppa.Domain.Users;

namespace Preppa.Api.Tests.Telegram;

/// <summary>
/// Audit 2026-12-22: sent messages carry customers' names, phones and addresses, so they are deleted after 30 days, with the
/// other bot history; and the monitoring page shows the queue. On a database of its own (<see cref="IsolatedApi"/>).
/// </summary>
public sealed class BotHistoryTests(IsolatedApi api) : IClassFixture<IsolatedApi>
{
    private const long Bot = 98_000_001;

    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task NightlyCleanUp_DeletesOldMessagesErrorsAndUpdates_KeepsWhatIsStillNeeded()
    {
        await EmptyAsync();
        await api.WithDbAsync(async db =>
        {
            db.OutboxMessages.AddRange(
                Message("eski yuborilgan", days: 31, sent: true),
                Message("eski yuborilmagan", days: 31, failed: true),
                Message("eski, navbatda", days: 31),
                Message("eski, bir marta aytiladigan", days: 31, sent: true, alertKey: "invoice:1"),
                Message("yangi", days: 29, sent: true));
            db.BotErrors.AddRange(Error("eski", days: 91), Error("yangi", days: 89));
            db.ReceivedUpdates.AddRange(Update(1, days: 8), Update(2, days: 6));
            return await db.SaveChangesAsync(Ct);
        });

        await RunAsync();

        Assert.Equal(
            ["eski, bir marta aytiladigan", "eski, navbatda", "yangi"],
            (await api.WithDbAsync(db => db.OutboxMessages.Select(message => message.Payload!).ToListAsync(Ct)))
                .Select(payload => JsonNode.Parse(payload)!["text"]!.GetValue<string>()).Order(StringComparer.Ordinal));
        Assert.Equal(["yangi"], await api.WithDbAsync(db => db.BotErrors.IgnoreQueryFilters().Select(error => error.Description).ToListAsync(Ct)));
        Assert.Equal([2L], await api.WithDbAsync(db => db.ReceivedUpdates.Select(update => update.UpdateId).ToListAsync(Ct)));
    }

    [Fact]
    public async Task NightlyCleanUp_GoesOnUntilNothingOldIsLeft()
    {
        await EmptyAsync();
        var rows = (2 * CleanupBotHistoryJob.BatchSize) + 1;
        await api.WithDbAsync(db => db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO outbox_messages (bot_id, chat_id, method, payload, attempts, next_attempt_at, sent_at, created_at)
            SELECT {Bot}, i, 'sendMessage', jsonb_build_object('text', 'eski'), 1, now() - interval '40 days', now() - interval '40 days', now() - interval '40 days'
            FROM generate_series(1, {rows}) AS i
            """, Ct));

        await RunAsync();

        Assert.Equal(0, await api.WithDbAsync(db => db.OutboxMessages.CountAsync(Ct)));
    }

    [Fact]
    public async Task MonitoringPage_ShowsTheQueue()
    {
        await EmptyAsync();
        var oldest = new DateTimeOffset(Now.Ticks - (Now.Ticks % TimeSpan.TicksPerSecond), TimeSpan.Zero).AddMinutes(-10);
        await api.WithDbAsync(async db =>
        {
            var waiting = Message("navbatda", days: 0);
            waiting.CreatedAt = oldest;
            var lately = Message("bugun yuborilmadi", days: 0, failed: true);
            var before = Message("kecha yuborilmadi", days: 2, failed: true);
            db.OutboxMessages.AddRange(waiting, Message("navbatda ham", days: 0), lately, before, Message("yuborildi", days: 0, sent: true));
            return await db.SaveChangesAsync(Ct);
        });
        using var client = api.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = TelegramUpdates.Bearer(await StatsSeed.AdminTokenAsync(api.Services, AdminRole.Support));

        var outbox = (await client.GetFromJsonAsync<JsonObject>("/api/admin/monitoring", Ct))!["outbox"]!;

        Assert.Equal((2, 1), (outbox["pending"]!.GetValue<int>(), outbox["failedLastDay"]!.GetValue<int>()));
        Assert.Equal(oldest, outbox["oldestPendingAt"]!.GetValue<DateTimeOffset>());
    }

    private async Task RunAsync()
    {
        await using var scope = api.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<CleanupBotHistoryJob>().RunAsync(Ct);
    }

    private Task EmptyAsync() => api.WithDbAsync(async db =>
    {
        await db.OutboxMessages.ExecuteDeleteAsync(Ct);
        await db.BotErrors.IgnoreQueryFilters().ExecuteDeleteAsync(Ct);
        return await db.ReceivedUpdates.ExecuteDeleteAsync(Ct);
    });

    private static OutboxMessage Message(string text, int days, bool sent = false, bool failed = false, string? alertKey = null)
    {
        var at = Now.AddDays(-days);
        return new OutboxMessage
        {
            BotId = Bot,
            ChatId = 1,
            Method = BotOutbox.SendMessage,
            Payload = new JsonObject { ["text"] = text }.ToJsonString(),
            AlertKey = alertKey,
            NextAttemptAt = at,
            SentAt = sent ? at : null,
            FailedAt = failed ? at : null,
            CreatedAt = at,
        };
    }

    private static BotError Error(string text, int days) =>
        new() { BotId = Bot, Method = "sendMessage", ErrorCode = 400, Description = text, CreatedAt = Now.AddDays(-days) };

    private static ReceivedUpdate Update(long id, int days) =>
        new() { BotId = Bot, UpdateId = id, Kind = "message", CreatedAt = Now.AddDays(-days) };
}
