using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Tests.Seed;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Telegram;
using Oshpazim.Tests.Shared;
using static Oshpazim.Api.Tests.Telegram.TelegramUpdates;

namespace Oshpazim.Api.Tests.Telegram;

/// <summary>
/// SPEC "Oshpaz botini yaratish" steps 4–7 and "Qabul mezonlari" → Botlar: set up within a minute, a new token
/// within a minute, the token in no log or API response.
/// </summary>
public sealed class ManagedBotTests(ApiPostgresFixture fixture)
{
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    private static long _nextBotId = 95_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CookConfirmsCreateMyBot_WithinAMinuteTheBotIsSetUp()
    {
        var api = fixture.Factory.Telegram;
        var cook = await PlatformBotTests.RegisterCookAsync(fixture.Factory, User(ApiSeed.NextTelegramId(), "Malika"));
        api.SetProfilePhoto(cook.OwnerTelegramId, hasPhoto: true);
        var botId = NextBotId();
        var token = NewToken(botId);
        api.SetManagedBotToken(botId, token);

        var watch = Stopwatch.StartNew();
        await DeliverToPlatformAsync(fixture.Factory, ManagedBot(cook.OwnerTelegramId, botId, "malika_x_bot"));
        var row = await WaitForBotAsync(fixture.Services, botId, bot => bot.ProfileSyncedAt != null);
        Assert.True(watch.Elapsed < Minute, $"Set up after {watch.Elapsed}.");

        Assert.Equal(cook.CookId, row.CookId);
        Assert.Equal("malika_x_bot", row.Username);
        Assert.Equal(CookBotStatus.Active, row.Status);
        Assert.Equal(token, Unprotect(fixture.Services, row));
        Assert.Matches("^[A-Za-z0-9_-]{43}$", row.WebhookSecret);
        Assert.False(row.HasMainWebApp);

        var calls = api.Calls.Where(call => call.BotId == botId).ToList();
        Assert.All(calls, call => Assert.Equal(token, call.Token));
        Assert.Equal("Malika", Single(calls, "setMyName").Field("name"));
        Assert.Equal(2, calls.Count(call => call.Method == "setMyDescription"));
        Assert.Contains(calls, call => call.Method == "setMyDescription" && call.Field("language_code") == "ru"
            && call.Field("description")!.StartsWith("Malika — домашняя еда", StringComparison.Ordinal));
        Assert.Equal(2, calls.Count(call => call.Method == "setMyShortDescription"));
        Assert.NotEmpty(Single(calls, "setMyProfilePhoto").Files);
        Assert.Equal(2, calls.Count(call => call.Method == "setMyCommands"));
        Assert.Equal(
            ["start", "menu", "orders", "help"],
            calls.First(call => call.Method == "setMyCommands").Json("commands")!.AsArray().Select(command => command!["command"]!.GetValue<string>()));
        var menuButton = Single(calls, "setChatMenuButton").Json("menu_button")!;
        Assert.Equal("web_app", menuButton["type"]!.GetValue<string>());
        Assert.Equal($"{ApiFactory.MiniAppUrl}?b={botId}", menuButton["web_app"]!["url"]!.GetValue<string>());
        Assert.Equal("false", Single(calls, "setMySettings").Field("can_read_all_group_messages"));

        var webhook = Single(calls, "setWebhook");
        Assert.Equal($"{ApiFactory.WebhookBaseUrl}/tg/{botId}", webhook.Field("url"));
        Assert.Equal(row.WebhookSecret, webhook.Field("secret_token"));
        Assert.Equal(
            ["message", "callback_query", "my_chat_member"],
            webhook.Json("allowed_updates")!.AsArray().Select(update => update!.GetValue<string>()));

        var ready = PlatformMessagesTo(api, cook.OwnerTelegramId).Last();
        Assert.Contains("@malika_x_bot", ready.Field("text"), StringComparison.Ordinal);
        Assert.Equal("https://t.me/malika_x_bot?startgroup=oshpazim", Button(ready)["url"]!.GetValue<string>());
    }

    [Fact]
    public async Task BotWhoseTokenNoLongerDecrypts_DoesNotHoldUpOtherBots()
    {
        var broken = await ApiSeed.SeedCookAsync(fixture.Services);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().CookBots.IgnoreQueryFilters()
                .Where(bot => bot.BotId == broken.BotId)
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(bot => bot.TokenEncrypted, new byte[] { 1, 2, 3 }).SetProperty(bot => bot.ProfileSyncedAt, (DateTimeOffset?)null),
                    Ct);
        }

        var cook = await PlatformBotTests.RegisterCookAsync(fixture.Factory, User(ApiSeed.NextTelegramId()));
        var botId = NextBotId();
        fixture.Factory.Telegram.SetManagedBotToken(botId, NewToken(botId));

        await DeliverToPlatformAsync(fixture.Factory, ManagedBot(cook.OwnerTelegramId, botId, "next_in_line_bot"));

        await WaitForBotAsync(fixture.Services, botId, bot => bot.ProfileSyncedAt != null);
        Assert.Null((await FindBotAsync(fixture.Services, broken.BotId))!.ProfileSyncedAt);
    }

    [Fact]
    public async Task BotSetUp_ReadsWhetherTheMainMiniAppIsOn()
    {
        var api = fixture.Factory.Telegram;
        var cook = await PlatformBotTests.RegisterCookAsync(fixture.Factory, User(ApiSeed.NextTelegramId()));
        var botId = NextBotId();
        api.SetManagedBotToken(botId, NewToken(botId));
        api.Enqueue(botId, "getMe", FakeTelegramResponse.Ok(new JsonObject
        {
            ["id"] = botId,
            ["is_bot"] = true,
            ["first_name"] = "Bot",
            ["username"] = "main_app_bot",
            ["can_join_groups"] = true,
            ["can_read_all_group_messages"] = false,
            ["supports_inline_queries"] = false,
            ["has_main_web_app"] = true,
        }));

        await DeliverToPlatformAsync(fixture.Factory, ManagedBot(cook.OwnerTelegramId, botId, "main_app_bot"));

        Assert.True((await WaitForBotAsync(fixture.Services, botId, bot => bot.ProfileSyncedAt != null)).HasMainWebApp);
    }

    [Fact]
    public async Task OwnerCreatesTheBot_ItIsMatchedBySuggestedUsername()
    {
        var owner = await ApiSeed.SeedAdminAsync(fixture.Services, AdminRole.Owner);
        var cook = await PlatformBotTests.RegisterCookAsync(fixture.Factory, User(ApiSeed.NextTelegramId(), "Dilnoza"));
        var botId = NextBotId();
        fixture.Factory.Telegram.SetManagedBotToken(botId, NewToken(botId));

        // Telegram usernames are case-insensitive; the owner may type capitals.
        await DeliverToPlatformAsync(fixture.Factory, ManagedBot(owner.TelegramId, botId, $"Dilnoza_{cook.CookId}_Bot"));

        Assert.Equal(cook.CookId, (await WaitForBotAsync(fixture.Services, botId, bot => true)).CookId);
    }

    [Fact]
    public async Task OwnerCreatesAnUnmatchedBot_IsAskedWhichCook_AndBindLinksIt()
    {
        var api = fixture.Factory.Telegram;
        var owner = await ApiSeed.SeedAdminAsync(fixture.Services, AdminRole.Owner);
        var cook = await PlatformBotTests.RegisterCookAsync(fixture.Factory, User(ApiSeed.NextTelegramId(), "Nodira"));
        var botId = NextBotId();
        api.SetManagedBotToken(botId, NewToken(botId));

        await DeliverToPlatformAsync(fixture.Factory, ManagedBot(owner.TelegramId, botId, "something_else_bot"));

        var question = PlatformMessagesTo(api, owner.TelegramId).Single(message => message.Field("text")!.Contains("something_else_bot", StringComparison.Ordinal));
        Assert.All(
            question.Json("reply_markup")!["inline_keyboard"]!.AsArray(),
            row => Assert.StartsWith($"bind:{botId}:", row![0]!["callback_data"]!.GetValue<string>(), StringComparison.Ordinal));
        Assert.Null(await FindBotAsync(fixture.Services, botId));

        // Someone who is not an owner cannot bind.
        await DeliverToPlatformAsync(fixture.Factory, Callback(User(cook.OwnerTelegramId), $"bind:{botId}:{cook.CookId}"));
        Assert.Null(await FindBotAsync(fixture.Services, botId));

        await DeliverToPlatformAsync(fixture.Factory, Callback(User(owner.TelegramId), $"bind:{botId}:{cook.CookId}"));

        var row = await WaitForBotAsync(fixture.Services, botId, bot => true);
        Assert.Equal(cook.CookId, row.CookId);
        Assert.Equal($"bot{botId}_bot", row.Username);
        Assert.Contains(PlatformMessagesTo(api, owner.TelegramId), message => message.Field("text") == $"@bot{botId}_bot boti Nodira oshpaziga bog'landi.");
    }

    [Fact]
    public async Task TokenReplaced_WithinAMinuteTheBotWorksWithTheNewToken()
    {
        var api = fixture.Factory.Telegram;
        var cook = await PlatformBotTests.RegisterCookAsync(fixture.Factory, User(ApiSeed.NextTelegramId()));
        var botId = NextBotId();
        api.SetManagedBotToken(botId, NewToken(botId));
        await DeliverToPlatformAsync(fixture.Factory, ManagedBot(cook.OwnerTelegramId, botId, "replace_me_bot"));
        var first = await WaitForBotAsync(fixture.Services, botId, bot => bot.ProfileSyncedAt != null);
        await ReplyToHelpAsync(fixture.Factory, botId, first.WebhookSecret);

        var newToken = NewToken(botId);
        api.SetManagedBotToken(botId, newToken);
        var watch = Stopwatch.StartNew();
        await DeliverToPlatformAsync(fixture.Factory, ManagedBot(cook.OwnerTelegramId, botId, "replace_me_bot"));
        var refreshed = await WaitForBotAsync(
            fixture.Services, botId, bot => bot.ProfileSyncedAt != null && bot.ProfileSyncedAt > first.ProfileSyncedAt);
        Assert.True(watch.Elapsed < Minute, $"Refreshed after {watch.Elapsed}.");

        Assert.Equal(newToken, Unprotect(fixture.Services, refreshed));
        Assert.Equal(first.WebhookSecret, refreshed.WebhookSecret);
        Assert.Equal(2, api.CallsTo(botId, "setWebhook").Count);
        Assert.Equal(newToken, api.CallsTo(botId, "setWebhook")[^1].Token);

        // The cached client of the old token is gone: replies use the new one.
        var reply = await ReplyToHelpAsync(fixture.Factory, botId, refreshed.WebhookSecret);
        Assert.Equal(newToken, reply.Token);
    }

    [Fact]
    public async Task RejectedToken_MarksTheBotRevokedAndAlertsOwners_UntilANewTokenComes()
    {
        var api = fixture.Factory.Telegram;
        var owner = await ApiSeed.SeedAdminAsync(fixture.Services, AdminRole.Owner);
        var cook = await PlatformBotTests.RegisterCookAsync(fixture.Factory, User(ApiSeed.NextTelegramId(), "Gulnora"));
        var botId = NextBotId();
        api.SetManagedBotToken(botId, NewToken(botId));
        api.Enqueue(botId, "setMyName", FakeTelegramResponse.Error(401, "Unauthorized"));

        await DeliverToPlatformAsync(fixture.Factory, ManagedBot(cook.OwnerTelegramId, botId, "revoked_bot"));

        await WaitForBotAsync(fixture.Services, botId, bot => bot.Status == CookBotStatus.TokenRevoked);
        await api.WaitForAsync(call => call.Method == "sendMessage"
            && call.Field("chat_id") == owner.TelegramId.ToString(CultureInfo.InvariantCulture)
            && call.Field("text")!.StartsWith("Gulnora: @revoked_bot", StringComparison.Ordinal));

        await DeliverToPlatformAsync(fixture.Factory, ManagedBot(cook.OwnerTelegramId, botId, "revoked_bot"));

        var row = await WaitForBotAsync(fixture.Services, botId, bot => bot.Status == CookBotStatus.Active && bot.ProfileSyncedAt != null);
        Assert.Equal(cook.CookId, row.CookId);
    }

    [Fact]
    public async Task BotTokens_AppearInNoLogAndNoBotError()
    {
        // The shared host (the one running the provisioning worker) logs at Trace into fixture.Logs.
        var factory = fixture.Factory;
        var logs = fixture.Logs;
        var api = factory.Telegram;
        var cook = await PlatformBotTests.RegisterCookAsync(factory, User(ApiSeed.NextTelegramId()));
        var botId = NextBotId();
        var firstToken = NewToken(botId);
        var secondToken = NewToken(botId);
        api.SetManagedBotToken(botId, firstToken);
        api.SetProfilePhoto(cook.OwnerTelegramId, hasPhoto: true);

        // Failures on the way: 429, a Telegram error, a network error whose message quotes the URL.
        api.Enqueue(botId, "setMyName", FakeTelegramResponse.TooManyRequests(retryAfter: 1));
        api.Enqueue(botId, "setMyProfilePhoto", FakeTelegramResponse.Error(400, "Bad Request: PHOTO_INVALID_DIMENSIONS"));
        api.On(botId, "setMyShortDescription", call => throw new HttpRequestException($"Failed: https://api.telegram.org/bot{call.Token}/setMyShortDescription"));

        await DeliverToPlatformAsync(factory, ManagedBot(cook.OwnerTelegramId, botId, "leak_check_bot"));
        await api.WaitForAsync(call => call.BotId == botId && call.Method == "setMyShortDescription");
        api.On(botId, "setMyShortDescription", _ => FakeTelegramResponse.Ok(true));

        api.SetManagedBotToken(botId, secondToken);
        await DeliverToPlatformAsync(factory, ManagedBot(cook.OwnerTelegramId, botId, "leak_check_bot"));
        var row = await WaitForBotAsync(factory.Services, botId, bot => bot.ProfileSyncedAt != null);
        await ReplyToHelpAsync(factory, botId, row.WebhookSecret);

        var secrets = new[] { firstToken, secondToken, firstToken[(firstToken.IndexOf(':') + 1)..], secondToken[(secondToken.IndexOf(':') + 1)..], TestSettings.TelegramPlatformBotToken, row.WebhookSecret };
        Assert.NotEmpty(logs.Entries);
        foreach (var entry in logs.Entries)
        {
            foreach (var secret in secrets)
            {
                Assert.DoesNotContain(secret, entry, StringComparison.Ordinal);
            }
        }

        await using var scope = factory.Services.CreateAsyncScope();
        var errors = await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().BotErrors.IgnoreQueryFilters()
            .Where(error => error.BotId == botId)
            .ToListAsync(Ct);
        Assert.Contains(errors, error => error.Method == "setMyProfilePhoto" && error.ErrorCode == 400);
        Assert.Contains(errors, error => error.Method == "setMyShortDescription" && error.ErrorCode == null);
        Assert.All(errors, error => Assert.DoesNotContain(error.Description ?? "", secrets.Select(s => s), StringComparer.Ordinal));
        Assert.All(errors, error => Assert.DoesNotContain("api.telegram.org", error.Description ?? "", StringComparison.Ordinal));
    }

    internal static long NextBotId() => Interlocked.Increment(ref _nextBotId);

    internal static string NewToken(long botId) => $"{botId}:{Guid.NewGuid():N}";

    internal static async Task DeliverToPlatformAsync(ApiFactory factory, JsonObject update)
    {
        using var client = factory.CreateClient();
        using var response = await PostAsync(client, PlatformBotId(factory.Services), PlatformSecret(factory.Services), update, Ct);
        response.EnsureSuccessStatusCode();
    }

    internal static async Task<CookBot> WaitForBotAsync(IServiceProvider services, long botId, Func<CookBot, bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (true)
        {
            if (await FindBotAsync(services, botId) is { } bot && condition(bot))
            {
                return bot;
            }

            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"Bot {botId} did not reach the expected state.");
            }

            await Task.Delay(100, Ct);
        }
    }

    internal static async Task<CookBot?> FindBotAsync(IServiceProvider services, long botId)
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().CookBots.IgnoreQueryFilters()
            .AsNoTracking().SingleOrDefaultAsync(bot => bot.BotId == botId, Ct);
    }

    private static async Task<TelegramCall> ReplyToHelpAsync(ApiFactory factory, long botId, string secret)
    {
        var user = User(ApiSeed.NextTelegramId());
        using var client = factory.CreateClient();
        (await PostAsync(client, botId, secret, Text(user, "/help"), Ct)).EnsureSuccessStatusCode();
        return factory.Telegram.CallsTo(botId, "sendMessage").Single(call => call.Field("chat_id") == user["id"]!.ToString());
    }

    private static string Unprotect(IServiceProvider services, CookBot bot) =>
        services.GetRequiredService<IBotTokenProtector>().Unprotect(bot.BotId, bot.TokenEncrypted);

    private static TelegramCall Single(IEnumerable<TelegramCall> calls, string method) => Assert.Single(calls, call => call.Method == method);

    private static IReadOnlyList<TelegramCall> PlatformMessagesTo(FakeTelegramApi api, long telegramId) =>
        [.. api.CallsTo(123456789, "sendMessage").Where(call => call.Field("chat_id") == telegramId.ToString(CultureInfo.InvariantCulture))];

    private static JsonNode Button(TelegramCall message) => message.Json("reply_markup")!["inline_keyboard"]![0]![0]!;
}
