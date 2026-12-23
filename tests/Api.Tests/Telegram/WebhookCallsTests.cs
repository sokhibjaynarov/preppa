using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Telegram;
using Preppa.Api.Tests.Owner;
using Preppa.Api.Tests.Seed;
using Preppa.Domain.Cooks;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Tests.Shared;
using static Preppa.Api.Tests.Telegram.TelegramUpdates;

namespace Preppa.Api.Tests.Telegram;

/// <summary>
/// An update's handler and the Bot API (audit 2026-12-22): while Telegram is slow to answer, the webhook holds no
/// database connection, whatever it has to ask. On a database of its own (<see cref="IsolatedApi"/>), so every open
/// transaction seen here is this test's.
/// </summary>
public sealed class WebhookCallsTests(IsolatedApi api) : IClassFixture<IsolatedApi>
{
    private static long _nextBotId = 96_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private long PlatformId => PlatformBotId(api.Services);

    // ---- the button's spinner ----

    [Fact]
    public async Task SlowCallbackAnswer_HoldsNoConnection_AndTheUpdateIsAlreadyHandled()
    {
        var cook = await ApiSeed.SeedCookAsync(api.Services);
        var user = User(ApiSeed.NextTelegramId());
        var held = api.Telegram.Hold(cook.BotId, "answerCallbackQuery", _ => true);
        using var client = api.Factory.CreateClient();

        var delivery = PostAsync(client, cook.BotId, cook.WebhookSecret, Callback(user, "lang:ru"), Ct);
        await api.Telegram.WaitForAsync(call => call.BotId == cook.BotId && call.Method == "answerCallbackQuery");

        Assert.Equal(0, await api.OpenTransactionsAsync());
        Assert.Equal(1, await QueuedAsync(cook.BotId, user));

        held.SetResult(null);
        using var response = await delivery;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task SlowCallbackAnswerOfThePlatformBot_HoldsNoConnection()
    {
        var user = User(ApiSeed.NextTelegramId());
        var data = Callback(user, "lang:ru");
        var queryId = data["callback_query"]!["id"]!.GetValue<string>();
        var held = api.Telegram.Hold(PlatformId, "answerCallbackQuery", call => call.Field("callback_query_id") == queryId);
        using var client = api.Factory.CreateClient();

        var delivery = PostAsync(client, PlatformId, PlatformSecret(api.Services), data, Ct);
        await api.Telegram.WaitForAsync(call => call.Method == "answerCallbackQuery" && call.Field("callback_query_id") == queryId);

        Assert.Equal(0, await api.OpenTransactionsAsync());
        Assert.True(await QueuedAsync(PlatformId, user) > 0);

        held.SetResult(null);
        using var response = await delivery;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task CallbackAnswerThatNeverComes_IsGivenUp_AndTheUpdateStaysHandled()
    {
        var cook = await ApiSeed.SeedCookAsync(api.Services);
        var user = User(ApiSeed.NextTelegramId());
        _ = api.Telegram.Hold(cook.BotId, "answerCallbackQuery", _ => true);
        using var client = api.Factory.CreateClient();

        var watch = Stopwatch.StartNew();
        using var response = await PostAsync(client, cook.BotId, cook.WebhookSecret, Callback(user, "lang:ru"), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"Answered after {watch.Elapsed}.");
        Assert.Equal(1, await QueuedAsync(cook.BotId, user));
    }

    // ---- a linked group's member count ----

    [Fact]
    public async Task SlowMemberCount_HoldsNoConnection_AndTheGroupIsAlreadyLinked()
    {
        var cook = await ApiSeed.SeedCookAsync(api.Services);
        var token = await GroupTokenAsync(cook.CookId);
        var chatId = -1_009_600_000_000 - ApiSeed.NextTelegramId();
        var held = api.Telegram.Hold(cook.BotId, "getChatMemberCount", _ => true);
        using var client = api.Factory.CreateClient();

        var delivery = PostAsync(client, cook.BotId, cook.WebhookSecret, GroupText(chatId, 1, $"/start@any_bot g_{token}"), Ct);
        await api.Telegram.WaitForAsync(call => call.BotId == cook.BotId && call.Method == "getChatMemberCount");

        Assert.Equal(0, await api.OpenTransactionsAsync());
        Assert.Null((await GroupAsync(chatId)).MemberCount);

        held.SetResult(FakeTelegramResponse.Ok(57));
        using var response = await delivery;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(57, (await GroupAsync(chatId)).MemberCount);
    }

    // ---- a managed bot's token ----

    [Fact]
    public async Task SlowManagedBotToken_HoldsNoConnection_ThenTheBotIsLinked()
    {
        var cook = await PlatformBotTests.RegisterCookAsync(api.Factory, User(ApiSeed.NextTelegramId()));
        var botId = NextBotId();
        var held = HoldToken(botId);
        using var client = api.Factory.CreateClient();

        var delivery = DeliverAsync(client, ManagedBot(cook.OwnerTelegramId, botId, "slow_token_bot"));
        await TokenAskedAsync(botId, times: 1);

        Assert.Equal(0, await api.OpenTransactionsAsync());

        held.SetResult(FakeTelegramResponse.Ok(Token(botId, 'a')));
        using var response = await delivery;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var row = (await ManagedBotTests.FindBotAsync(api.Services, botId))!;
        Assert.Equal(cook.CookId, row.CookId);
        Assert.Equal(Token(botId, 'a'), Unprotect(row));
    }

    [Fact]
    public async Task TokenStoredWhileAnOlderOneWasOnItsWay_IsNeverOverwritten()
    {
        // Two managed_bot updates: the first one's answer (the token before the last change) arrives last.
        var cook = await PlatformBotTests.RegisterCookAsync(api.Factory, User(ApiSeed.NextTelegramId()));
        var botId = NextBotId();
        api.Telegram.SetManagedBotToken(botId, Token(botId, 'a'));
        using var client = api.Factory.CreateClient();
        (await DeliverAsync(client, ManagedBot(cook.OwnerTelegramId, botId, "race_bot"))).Dispose();

        var held = HoldToken(botId);
        var olderUpdate = ManagedBot(cook.OwnerTelegramId, botId, "race_bot");
        var older = DeliverAsync(client, olderUpdate);
        await TokenAskedAsync(botId, times: 2);
        api.Telegram.SetManagedBotToken(botId, Token(botId, 'c'));
        using (var newer = await DeliverAsync(client, ManagedBot(cook.OwnerTelegramId, botId, "race_bot")))
        {
            Assert.Equal(HttpStatusCode.OK, newer.StatusCode);
        }

        held.SetResult(FakeTelegramResponse.Ok(Token(botId, 'b')));
        using (var late = await older)
        {
            // Not stored and not lost: Telegram delivers the update again, which asks for the token anew.
            Assert.Equal(HttpStatusCode.InternalServerError, late.StatusCode);
        }

        Assert.Equal(Token(botId, 'c'), Unprotect((await ManagedBotTests.FindBotAsync(api.Services, botId))!));
        using var again = await DeliverAsync(client, olderUpdate);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(Token(botId, 'c'), Unprotect((await ManagedBotTests.FindBotAsync(api.Services, botId))!));
    }

    [Fact]
    public async Task OwnersTokenRefresh_HoldsNoConnectionWhileTelegramAnswers()
    {
        var cook = await PlatformBotTests.RegisterCookAsync(api.Factory, User(ApiSeed.NextTelegramId()));
        var botId = NextBotId();
        using var client = api.Factory.CreateClient();
        (await DeliverAsync(client, ManagedBot(cook.OwnerTelegramId, botId, "refresh_slow_bot"))).Dispose();
        var held = HoldToken(botId);
        using var owner = api.Factory.CreateClient();
        owner.DefaultRequestHeaders.Authorization = Bearer(await StatsSeed.AdminTokenAsync(api.Services, AdminRole.Owner));

        var refresh = owner.PostAsync(new Uri($"/api/admin/cooks/{cook.CookId}/bot/refresh-token", UriKind.Relative), null, Ct);
        await TokenAskedAsync(botId, times: 2);
        Assert.Equal(0, await api.OpenTransactionsAsync());

        held.SetResult(FakeTelegramResponse.Ok(Token(botId, 'n')));
        using var response = await refresh;
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(Token(botId, 'n'), Unprotect((await ManagedBotTests.FindBotAsync(api.Services, botId))!));
    }

    // ---- the platform bot's own name ----

    /// <summary>Telegram did not answer when the API started: the first reply that names the platform bot needs it.</summary>
    [Fact]
    public async Task NameOfThePlatformBotNotKnownYet_HoldsNoConnectionWhileTelegramTellsIt()
    {
        var user = User(ApiSeed.NextTelegramId());
        await PlatformBotTests.RegisterCookAsync(api.Factory, user);
        var queued = await QueuedAsync(PlatformId, user);
        await using var restarted = new ApiFactory(api.ConnectionString);
        var held = restarted.Telegram.Hold(PlatformId, "getMe", _ => true);
        using var client = restarted.CreateClient();

        var delivery = DeliverAsync(client, Text(user, "/start")); // a cook without a bot: "Botimni yaratish"
        await restarted.Telegram.WaitForAsync(call => call.BotId == PlatformId && call.Method == "getMe");

        Assert.Equal(0, await api.OpenTransactionsAsync());

        held.SetResult(null);
        using var response = await delivery;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(queued + 1, await QueuedAsync(PlatformId, user));
    }

    // ---- helpers ----

    private static long NextBotId() => Interlocked.Increment(ref _nextBotId);

    private static string Token(long botId, char fill) => $"{botId.ToString(CultureInfo.InvariantCulture)}:{new string(fill, 35)}";

    private string Unprotect(CookBot bot) => ManagedBotTests.Unprotect(api.Services, bot);

    private Task<HttpResponseMessage> DeliverAsync(HttpClient client, JsonObject update) =>
        PostAsync(client, PlatformId, PlatformSecret(api.Services), update, Ct);

    private TaskCompletionSource<FakeTelegramResponse?> HoldToken(long botId) =>
        api.Telegram.Hold(PlatformId, "getManagedBotToken", call => call.Field("user_id") == botId.ToString(CultureInfo.InvariantCulture));

    private async Task TokenAskedAsync(long botId, int times)
    {
        var text = botId.ToString(CultureInfo.InvariantCulture);
        var until = DateTime.UtcNow.AddSeconds(15);
        while (api.Telegram.CallsTo(PlatformId, "getManagedBotToken").Count(call => call.Field("user_id") == text) < times)
        {
            Assert.True(DateTime.UtcNow < until, "The token was not asked for.");
            await Task.Delay(25, Ct);
        }
    }

    private async Task<string> GroupTokenAsync(long cookId)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<GroupLinks>().ActiveTokenAsync(cookId, Ct);
    }

    private Task<TgGroup> GroupAsync(long chatId) => api.WithDbAsync(db =>
        db.TgGroups.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking().SingleAsync(group => group.ChatId == chatId, Ct));

    private Task<int> QueuedAsync(long botId, JsonObject user)
    {
        var chatId = user["id"]!.GetValue<long>();
        return api.WithDbAsync(db => db.OutboxMessages.CountAsync(message => message.BotId == botId && message.ChatId == chatId, Ct));
    }
}
