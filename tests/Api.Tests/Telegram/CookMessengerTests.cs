using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Telegram;
using Oshpazim.Api.Telegram.Outbox;
using Oshpazim.Api.Tests.Seed;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Platform;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Tests.Shared;

namespace Oshpazim.Api.Tests.Telegram;

/// <summary>
/// SPEC "Oshpazga xabarlar qaysi botdan": a cook message goes from the cook's own bot when it may write to the cook
/// (active, <c>cook_chat_access</c>), carrying the platform bot as its fallback; otherwise from the platform bot with
/// a daily hint. On a 403 or 401 the same outbox row moves to the platform bot (sent once, no owner alert); 5xx and
/// 429 stay on the cook's bot; order within the chat holds.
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

    [Theory]
    [InlineData(CookBotStatus.TokenRevoked)]
    [InlineData(CookBotStatus.Disabled)]
    public async Task BrokenBot_PlatformBotCarriesIt_WithTheBrokenHint(CookBotStatus status)
    {
        var cook = await ApiSeed.SeedCookAsync(Services, status: status, cookChatAccess: true);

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
            FakeTelegramResponse.Error(403, "Forbidden: bot was blocked by the user"),
            FakeTelegramResponse.Error(403, "Forbidden: bot was blocked by the user"));

        await using (var scope = Services.CreateAsyncScope())
        {
            var messenger = scope.ServiceProvider.GetRequiredService<CookMessenger>();
            await messenger.SendAsync((await messenger.ChatAsync(cook.CookId, Ct))!, ["1-qism", "2-qism"], Ct);
            await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().SaveChangesAsync(Ct);
            scope.ServiceProvider.GetRequiredService<AfterCommit>().Run();
        }

        var texts = await TextsAsync(PlatformId, cook.OwnerTelegramId);
        Assert.Equal("1-qism", texts[0]);
        Assert.Equal("2-qism", texts[1]);
        Assert.StartsWith("Xabarlar endi", texts[2], StringComparison.Ordinal);
        Assert.Equal(3, texts.Count);
    }

    private async Task NotifyAsync(SeededCook cook, string text, OutboxFailureAlert? alert = null)
    {
        await using var scope = Services.CreateAsyncScope();
        var messenger = scope.ServiceProvider.GetRequiredService<CookMessenger>();
        var chat = await messenger.ChatAsync(cook.CookId, Ct);
        await messenger.SendAsync(chat!, [text], Ct, failureAlert: alert);
        await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().SaveChangesAsync(Ct);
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

    private async Task<T> WithDbAsync<T>(Func<OshpazimDbContext, Task<T>> read)
    {
        await using var scope = Services.CreateAsyncScope();
        return await read(scope.ServiceProvider.GetRequiredService<OshpazimDbContext>());
    }
}
