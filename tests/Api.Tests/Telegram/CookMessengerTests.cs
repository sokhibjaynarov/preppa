using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Telegram;
using Preppa.Api.Telegram.Outbox;
using Preppa.Api.Tests.Seed;
using Preppa.Domain.Cooks;
using Preppa.Domain.Platform;
using Preppa.Infrastructure.Persistence;
using Preppa.Tests.Shared;
using Telegram.Bot.Types.ReplyMarkups;

namespace Preppa.Api.Tests.Telegram;

/// <summary>
/// SPEC "Oshpazga xabarlar qaysi botdan": a cook message goes from the cook's own bot when it may write to the cook
/// (active, <c>cook_chat_access</c>), carrying the platform bot as its fallback; otherwise from the platform bot with
/// a daily hint. On a 403, a 400 "chat not found" or a 401 the same outbox row (with the rest of its line) moves to the platform bot (sent once, no owner alert); 5xx and
/// 429 stay on the cook's bot until the attempts are used up, then the row moves too; order within the chat holds.
/// </summary>
public sealed class CookMessengerTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IServiceProvider Services => fixture.Services;

    private FakeTelegramApi Api => fixture.Factory.Telegram;

    private long PlatformId => TelegramUpdates.PlatformBotId(Services);

    // ---- which bot ----

    [Fact]
    public async Task CookWhoPressedStart_GetsItFromTheirOwnBot_WithThePlatformBotAsFallback()
    {
        var cook = await ApiSeed.SeedCookAsync(Services, cookChatAccess: true);

        await NotifyAsync(cook, "Salom");

        Assert.Equal(["Salom"], await TextsAsync(cook.BotId, cook.OwnerTelegramId));
        Assert.Empty(await TextsAsync(PlatformId, cook.OwnerTelegramId));
        var row = Assert.Single(await RowsAsync(cook.OwnerTelegramId));
        Assert.Equal(cook.BotId, row.BotId);
        Assert.Equal(PlatformId, row.FallbackBotId);
    }

    [Fact]
    public async Task CookWhoHasNotPressedStart_GetsItFromThePlatformBot_WithTheStartHint()
    {
        var cook = await ApiSeed.SeedCookAsync(Services, cookChatAccess: false);

        await NotifyAsync(cook, "Salom");

        var calls = await Outbox.MessagesAsync(fixture.Factory, PlatformId, cook.OwnerTelegramId);
        Assert.Equal("Salom", calls[0].Field("text"));
        Assert.Equal($"Xabarlar endi @cook_{cook.BotId}_bot botingizdan keladi. Botni oching va Start bosing.", calls[1].Field("text"));
        var button = calls[1].Json("reply_markup")!["inline_keyboard"]![0]![0]!;
        Assert.Equal("Botni ochish", button["text"]!.GetValue<string>());
        Assert.Equal($"https://t.me/cook_{cook.BotId}_bot?start=cook", button["url"]!.GetValue<string>());
        Assert.Equal(2, calls.Count);
        Assert.Empty(await TextsAsync(cook.BotId, cook.OwnerTelegramId));
    }

    [Fact]
    public async Task BrokenBot_PlatformBotCarriesIt_WithTheBrokenHint()
    {
        var cook = await ApiSeed.SeedCookAsync(Services, status: CookBotStatus.TokenRevoked, cookChatAccess: true);

        await NotifyAsync(cook, "Salom");

        var texts = await TextsAsync(PlatformId, cook.OwnerTelegramId);
        Assert.Equal("Salom", texts[0]);
        Assert.StartsWith($"Botingiz @cook_{cook.BotId}_bot hozir ishlamayapti", texts[1], StringComparison.Ordinal);
        Assert.Equal(2, texts.Count);
    }

    [Fact]
    public async Task CookWithNoBotYet_PlatformBot_NoHint()
    {
        var cook = await ApiSeed.SeedCookAsync(Services, cookChatAccess: false);
        await WithDbAsync(db => db.CookBots.IgnoreQueryFilters().Where(bot => bot.CookId == cook.CookId).ExecuteDeleteAsync(Ct));

        await NotifyAsync(cook, "Salom");

        Assert.Equal(["Salom"], await TextsAsync(PlatformId, cook.OwnerTelegramId));
    }

    [Fact]
    public async Task Hint_AtMostOnceADay()
    {
        var cook = await ApiSeed.SeedCookAsync(Services, cookChatAccess: false);

        await NotifyAsync(cook, "Bir");
        await NotifyAsync(cook, "Ikki");
        await WithDbAsync(db => db.CookBots.IgnoreQueryFilters().Where(bot => bot.CookId == cook.CookId)
            .ExecuteUpdateAsync(set => set.SetProperty(bot => bot.CookStartHintAt, DateTimeOffset.UtcNow.AddHours(-25)), Ct));
        await NotifyAsync(cook, "Uch");

        var texts = await TextsAsync(PlatformId, cook.OwnerTelegramId);
        Assert.Equal(5, texts.Count);
        Assert.Equal(["Bir", "Ikki", "Uch"], texts.Where(text => !text.StartsWith("Xabarlar endi", StringComparison.Ordinal)));
        Assert.StartsWith("Xabarlar endi", texts[1], StringComparison.Ordinal);
        Assert.StartsWith("Xabarlar endi", texts[4], StringComparison.Ordinal);
    }

    [Fact]
    public async Task CookWithoutTelegram_NothingIsQueued()
    {
        var cook = await ApiSeed.SeedCookAsync(Services, cookChatAccess: true);
        await WithDbAsync(db => db.Users.IgnoreQueryFilters().Where(user => user.Id == cook.OwnerUserId)
            .ExecuteUpdateAsync(set => set
                .SetProperty(user => user.TelegramUserId, (long?)null)
                .SetProperty(user => user.Phone, "+99890" + (cook.OwnerTelegramId % 10_000_000).ToString("D7", CultureInfo.InvariantCulture)), Ct));

        await using var scope = Services.CreateAsyncScope();
        Assert.Null(await scope.ServiceProvider.GetRequiredService<CookMessenger>().ChatAsync(cook.CookId, Ct));
    }

    // ---- the fallback in the outbox sender ----

    [Theory]
    [InlineData(403, "Forbidden: bot was blocked by the user", "Xabarlar endi")]
    [InlineData(403, "Forbidden: bot can't initiate conversation with a user", "Xabarlar endi")]
    [InlineData(400, "Bad Request: chat not found", "Xabarlar endi")] // the cook never opened the bot
    [InlineData(401, "Unauthorized", "Botingiz")]
    public async Task OwnBotRefuses_TheSameRowMovesToThePlatformBot_SentOnce_NoOwnerAlert(int code, string description, string hint)
    {
        var cook = await ApiSeed.SeedCookAsync(Services, cookChatAccess: true);
        Api.Enqueue(cook.BotId, "sendMessage", FakeTelegramResponse.Error(code, description));
        var alert = new OutboxFailureAlert("owner.summary_failed", $"summary:test-{cook.CookId}", new Dictionary<string, string> { ["cook"] = "x", ["date"] = "y" });

        await NotifyAsync(cook, "Xulosa", alert);

        var platform = await TextsAsync(PlatformId, cook.OwnerTelegramId);
        Assert.Equal("Xulosa", platform[0]);
        Assert.StartsWith(hint, platform[1], StringComparison.Ordinal);
        Assert.Equal(2, platform.Count);
        Assert.Single(Calls(cook.BotId, cook.OwnerTelegramId));
        var row = (await RowsAsync(cook.OwnerTelegramId)).First();
        Assert.Equal(PlatformId, row.BotId);
        Assert.Null(row.FallbackBotId);
        Assert.NotNull(row.SentAt);
        Assert.Null(row.FailedAt);
        Assert.False(await WithDbAsync(db => db.OutboxMessages.AnyAsync(message => message.AlertKey == alert.Event, Ct)));
        Assert.Equal(code == 401, await AccessAsync(cook)); // 403 or chat not found: the bot may not write to the cook
    }

    [Theory]
    [InlineData(500)]
    [InlineData(429)]
    public async Task OwnBotFailsForAMoment_ItIsRetriedThere_NotMoved(int code)
    {
        var cook = await ApiSeed.SeedCookAsync(Services, cookChatAccess: true);
        Api.Enqueue(cook.BotId, "sendMessage", code == 429 ? FakeTelegramResponse.TooManyRequests(retryAfter: 1) : FakeTelegramResponse.Error(500, "Internal Server Error"));

        await NotifyAsync(cook, "Salom");
        await Outbox.DrainedAsync(Services, cook.OwnerTelegramId);

        Assert.Equal(2, Calls(cook.BotId, cook.OwnerTelegramId).Count);
        Assert.Empty(await TextsAsync(PlatformId, cook.OwnerTelegramId));
        Assert.Equal(cook.BotId, Assert.Single(await RowsAsync(cook.OwnerTelegramId)).BotId);
        Assert.True(await AccessAsync(cook));
    }

    [Fact]
    public async Task MovedRowRefusedByThePlatformToo_FailsForGood_AndAlertsTheOwnersOnce()
    {
        var cook = await ApiSeed.SeedCookAsync(Services, cookChatAccess: true);
        var owner = await ApiSeed.SeedAdminAsync(Services, Domain.Users.AdminRole.Owner);
        Api.Enqueue(cook.BotId, "sendMessage", FakeTelegramResponse.Error(403, "Forbidden: bot was blocked by the user"));
        Api.Enqueue(PlatformId, "sendMessage", call => call.Field("chat_id") == Chat(cook.OwnerTelegramId), FakeTelegramResponse.Error(403, "Forbidden: bot was blocked by the user"));
        var alert = new OutboxFailureAlert("owner.summary_failed", $"summary:test-{cook.CookId}", new Dictionary<string, string> { ["cook"] = "x", ["date"] = "y" });

        await NotifyAsync(cook, "Xulosa", alert);
        await Outbox.DrainedAsync(Services, cook.OwnerTelegramId);
        await Outbox.DrainedAsync(Services, owner.TelegramId);

        var row = (await RowsAsync(cook.OwnerTelegramId)).First();
        Assert.NotNull(row.FailedAt);
        Assert.Equal(PlatformId, row.BotId);
        Assert.True(await WithDbAsync(db => db.OutboxMessages.AnyAsync(message => message.AlertKey == alert.Event && message.ChatId == owner.TelegramId, Ct)));
    }

    [Fact]
    public async Task TwoPartsRefused_BothMove_InOrder_ThenTheHint()
    {
        var cook = await ApiSeed.SeedCookAsync(Services, cookChatAccess: true);
        Api.Enqueue(
            cook.BotId,
            "sendMessage",
            FakeTelegramResponse.Error(403, "Forbidden: bot was blocked by the user"));

        await using (var scope = Services.CreateAsyncScope())
        {
            var messenger = scope.ServiceProvider.GetRequiredService<CookMessenger>();
            await messenger.SendAsync((await messenger.ChatAsync(cook.CookId, Ct))!, ["1-qism", "2-qism"], Ct);
            await scope.ServiceProvider.GetRequiredService<PreppaDbContext>().SaveChangesAsync(Ct);
            scope.ServiceProvider.GetRequiredService<AfterCommit>().Run();
        }

        var texts = await TextsAsync(PlatformId, cook.OwnerTelegramId);
        Assert.Equal("1-qism", texts[0]);
        Assert.Equal("2-qism", texts[1]);
        Assert.StartsWith("Xabarlar endi", texts[2], StringComparison.Ordinal);
        Assert.Equal(3, texts.Count);
    }

    [Fact]
    public async Task OwnBotRefusesTheFirstPart_TheLaterPartsMoveWithIt_NoneIsTriedOnTheOwnBotAgain()
    {
        // Review: the later rows used to stay in the cook bot's line, so a message queued meanwhile for the platform
        // bot (access is already off) could overtake them. All rows of that line that carry a fallback move at once.
        var cook = await ApiSeed.SeedCookAsync(Services, cookChatAccess: true);
        Api.Enqueue(cook.BotId, "sendMessage", FakeTelegramResponse.Error(403, "Forbidden: bot was blocked by the user"));

        await using (var scope = Services.CreateAsyncScope())
        {
            var messenger = scope.ServiceProvider.GetRequiredService<CookMessenger>();
            await messenger.SendAsync((await messenger.ChatAsync(cook.CookId, Ct))!, ["1-qism", "2-qism", "3-qism"], Ct);
            await scope.ServiceProvider.GetRequiredService<PreppaDbContext>().SaveChangesAsync(Ct);
            scope.ServiceProvider.GetRequiredService<AfterCommit>().Run();
        }

        var texts = await TextsAsync(PlatformId, cook.OwnerTelegramId);
        Assert.Equal(["1-qism", "2-qism", "3-qism"], texts.Take(3));
        Assert.StartsWith("Xabarlar endi", texts[3], StringComparison.Ordinal);
        Assert.Equal(4, texts.Count);
        Assert.Single(Calls(cook.BotId, cook.OwnerTelegramId));
        Assert.All(await RowsAsync(cook.OwnerTelegramId), row => Assert.Null(row.FallbackBotId));
    }

    [Fact]
    public async Task OwnBotKeepsFailingUntilTheLastAttempt_TheCooksMessageStillGoesOutFromThePlatformBot()
    {
        // Review: a cook message must not be lost because the cook's own bot is down for minutes (SPEC: the platform
        // bot is the fallback); only the platform bot failing too ends it.
        var cook = await ApiSeed.SeedCookAsync(Services, cookChatAccess: true);
        Api.Enqueue(cook.BotId, "sendMessage", FakeTelegramResponse.Error(500, "Internal Server Error"));
        var now = DateTimeOffset.UtcNow;
        await WithDbAsync(async db =>
        {
            db.OutboxMessages.Add(new OutboxMessage
            {
                BotId = cook.BotId,
                ChatId = cook.OwnerTelegramId,
                Method = BotOutbox.SendMessage,
                Payload = "{\"text\":\"Xulosa\"}",
                FallbackBotId = PlatformId,
                Attempts = OutboxOutcomes.AttemptsBeforeFallback - 1,
                NextAttemptAt = now,
                CreatedAt = now,
            });
            await db.SaveChangesAsync(Ct);
            return true;
        });

        var texts = await TextsAsync(PlatformId, cook.OwnerTelegramId);

        Assert.Equal("Xulosa", texts[0]);
        var row = (await RowsAsync(cook.OwnerTelegramId)).First();
        Assert.Equal(PlatformId, row.BotId);
        Assert.NotNull(row.SentAt);
        Assert.Null(row.FailedAt);
        Assert.True(await AccessAsync(cook)); // a 5xx says nothing about whether the cook pressed Start
    }

    [Fact]
    public async Task LongText_GoesInParts_WithTheButtonsUnderTheLast()
    {
        // Telegram takes at most 4096 characters: a long "/today" used to be refused as a whole.
        var cook = await ApiSeed.SeedCookAsync(Services, cookChatAccess: true);
        var lines = Enumerable.Range(1, 300).Select(i => $"{i}-manzil, Amir Temur ko'chasi: {i} ta buyurtma").ToList();
        await using (var scope = Services.CreateAsyncScope())
        {
            var messenger = scope.ServiceProvider.GetRequiredService<CookMessenger>();
            await messenger.SendAsync(
                (await messenger.ChatAsync(cook.CookId, Ct))!, string.Join('\n', lines), Ct, new InlineKeyboardMarkup(InlineKeyboardButton.WithCallbackData("OK", "ok")));
            await scope.ServiceProvider.GetRequiredService<PreppaDbContext>().SaveChangesAsync(Ct);
            scope.ServiceProvider.GetRequiredService<AfterCommit>().Run();
        }

        var calls = await Outbox.MessagesAsync(fixture.Factory, cook.BotId, cook.OwnerTelegramId);

        Assert.True(calls.Count > 1);
        Assert.All(calls, call => Assert.True(call.Field("text")!.Length <= 4096));
        Assert.Equal(lines, calls.SelectMany(call => call.Field("text")!.Split('\n')));
        Assert.All(calls.SkipLast(1), call => Assert.Null(call.Field("reply_markup")));
        Assert.Contains("OK", calls[^1].Field("reply_markup"), StringComparison.Ordinal);
    }

    private async Task NotifyAsync(SeededCook cook, string text, OutboxFailureAlert? alert = null)
    {
        await using var scope = Services.CreateAsyncScope();
        var messenger = scope.ServiceProvider.GetRequiredService<CookMessenger>();
        var chat = await messenger.ChatAsync(cook.CookId, Ct);
        await messenger.SendAsync(chat!, [text], Ct, failureAlert: alert);
        await scope.ServiceProvider.GetRequiredService<PreppaDbContext>().SaveChangesAsync(Ct);
        scope.ServiceProvider.GetRequiredService<AfterCommit>().Run();
    }

    private async Task<List<string>> TextsAsync(long botId, long chatId) =>
        [.. (await Outbox.MessagesAsync(fixture.Factory, botId, chatId)).Select(call => call.Field("text")!)];

    private List<TelegramCall> Calls(long botId, long chatId) =>
        [.. Api.CallsTo(botId, "sendMessage").Where(call => call.Field("chat_id") == Chat(chatId))];

    private static string Chat(long chatId) => chatId.ToString(CultureInfo.InvariantCulture);

    private Task<List<OutboxMessage>> RowsAsync(long chatId) =>
        WithDbAsync(db => db.OutboxMessages.AsNoTracking().Where(row => row.ChatId == chatId).OrderBy(row => row.Id).ToListAsync(Ct));

    private Task<bool> AccessAsync(SeededCook cook) =>
        WithDbAsync(db => db.CookBots.IgnoreQueryFilters().Where(bot => bot.BotId == cook.BotId).Select(bot => bot.CookChatAccess).SingleAsync(Ct));

    private async Task<T> WithDbAsync<T>(Func<PreppaDbContext, Task<T>> read)
    {
        await using var scope = Services.CreateAsyncScope();
        return await read(scope.ServiceProvider.GetRequiredService<PreppaDbContext>());
    }
}
