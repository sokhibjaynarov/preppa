using System.Diagnostics;
using System.Globalization;
using System.Net;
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
/// SPEC "Oshpaz botini yaratish" steps 2–4 and 7, "Qabul mezonlari" → Botlar: a bot is linked only to the cook
/// whose pending request its creator holds; a new token arrives within a minute; tokens appear in no log.
/// </summary>
public sealed class ManagedBotTests(ApiPostgresFixture fixture)
{
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    private static long _nextBotId = 95_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private FakeTelegramApi Api => fixture.Factory.Telegram;

    [Fact]
    public async Task CookConfirmsCreateMyBot_WithinAMinuteTheBotIsSetUp()
    {
        var cook = await PlatformBotTests.RegisterCookAsync(fixture.Factory, User(ApiSeed.NextTelegramId(), "Malika"));
        var botId = NextBotId();
        var token = NewToken(botId);
        Api.SetManagedBotToken(botId, token);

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

        var calls = Api.Calls.Where(call => call.BotId == botId).ToList();
        Assert.All(calls, call => Assert.Equal(token, call.Token));
        Assert.Equal("Malika", Single(calls, "setMyName").Field("name"));
        Assert.Equal(2, calls.Count(call => call.Method == "setMyDescription"));
        Assert.Contains(calls, call => call.Method == "setMyDescription" && call.Field("language_code") == "ru"
            && call.Field("description")!.StartsWith("Malika — домашняя еда", StringComparison.Ordinal));
        Assert.Equal(2, calls.Count(call => call.Method == "setMyShortDescription"));
        var botPhoto = Assert.Single(Single(calls, "setMyProfilePhoto").FileContents);
        Assert.Equal([0xFF, 0xD8], botPhoto[..2]); // JPEG made from the cook's photo in R2
        Assert.Equal(2, calls.Count(call => call.Method == "setMyCommands"));
        Assert.Equal(
            ["start", "menu", "orders", "language", "help"],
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

        var ready = (await PlatformMessagesAsync(cook.OwnerTelegramId))[^1];
        Assert.Contains("@malika_x_bot", ready.Field("text"), StringComparison.Ordinal);
        Assert.Contains("Start", ready.Field("text"), StringComparison.Ordinal);
        var keyboard = ready.Json("reply_markup")!["inline_keyboard"]!;
        // First "open the bot" (the cook presses Start, so the bot may write to them), then "add to a group".
        Assert.Equal("Botni ochish", keyboard[0]![0]!["text"]!.GetValue<string>());
        Assert.Equal("https://t.me/malika_x_bot?start=cook", keyboard[0]![0]!["url"]!.GetValue<string>());
        Assert.Equal(
            $"https://t.me/malika_x_bot?startgroup=g_{await CookBotTests.ActiveGroupTokenAsync(fixture.Services, cook.CookId)}",
            keyboard[1]![0]!["url"]!.GetValue<string>());
    }

    [Fact]
    public async Task StrangerCreatesABotUnderTheCooksSuggestedUsername_ItIsNotLinkedAndOwnersAreWarned()
    {
        // C1: the suggested username is not a credential. Only the person a request was written for may link a bot.
        var owner = await ApiSeed.SeedAdminAsync(fixture.Services, AdminRole.Owner);
        var cook = await PlatformBotTests.RegisterCookAsync(fixture.Factory, User(ApiSeed.NextTelegramId(), "Malika"));
        var stranger = ApiSeed.NextTelegramId();
        var botId = NextBotId();

        await DeliverToPlatformAsync(fixture.Factory, ManagedBot(stranger, botId, cook.SuggestedUsername));

        Assert.Null(await FindBotAsync(fixture.Services, botId));
        Assert.DoesNotContain(Api.CallsTo(PlatformBotId(fixture.Services), "getManagedBotToken"), call => call.Field("user_id") == Text(botId));
        var warning = (await PlatformMessagesAsync(owner.TelegramId)).Last(message => message.Field("text")!.Contains(cook.SuggestedUsername, StringComparison.Ordinal));
        Assert.Contains("bog'lanmadi", warning.Field("text"), StringComparison.Ordinal);
        Assert.Contains(Text(stranger), warning.Field("text"), StringComparison.Ordinal);

        // The cook's own creation still works afterwards.
        var cooksBot = NextBotId();
        await DeliverToPlatformAsync(fixture.Factory, ManagedBot(cook.OwnerTelegramId, cooksBot, "malika_real_bot"));
        Assert.Equal(cook.CookId, (await WaitForBotAsync(fixture.Services, cooksBot, _ => true)).CookId);
    }

    [Fact]
    public async Task CreatorWhoseRequestExpired_IsNotLinked()
    {
        var owner = await ApiSeed.SeedAdminAsync(fixture.Services, AdminRole.Owner);
        var cook = await PlatformBotTests.RegisterCookAsync(fixture.Factory, User(ApiSeed.NextTelegramId()));
        await PlatformBotTests.ExpireRequestsAsync(fixture.Services, cook.CookId);
        var botId = NextBotId();

        await DeliverToPlatformAsync(fixture.Factory, ManagedBot(cook.OwnerTelegramId, botId, cook.SuggestedUsername));

        Assert.Null(await FindBotAsync(fixture.Services, botId));
        Assert.Contains(await PlatformMessagesAsync(owner.TelegramId), message => message.Field("text")!.Contains(cook.SuggestedUsername, StringComparison.Ordinal)
            && message.Field("text")!.Contains("bog'lanmadi", StringComparison.Ordinal));
    }

    [Fact]
    public async Task OwnerWithRequestsForSeveralCooks_IsMatchedByTheSuggestedUsername_CaseInsensitively()
    {
        var owner = await ApiSeed.SeedAdminAsync(fixture.Services, AdminRole.Owner);
        var first = await PlatformBotTests.RegisterCookAsync(fixture.Factory, User(ApiSeed.NextTelegramId(), "Aziza"));
        var second = await PlatformBotTests.RegisterCookAsync(fixture.Factory, User(ApiSeed.NextTelegramId(), "Barno"));
        await RequestForAsync(owner.TelegramId, first, second);
        var botId = NextBotId();

        await DeliverToPlatformAsync(fixture.Factory, ManagedBot(owner.TelegramId, botId, second.SuggestedUsername.ToUpperInvariant()));

        Assert.Equal(second.CookId, (await WaitForBotAsync(fixture.Services, botId, _ => true)).CookId);
        Assert.NotEqual(first.CookId, second.CookId);
    }

    [Fact]
    public async Task OwnerWithRequestsForSeveralCooks_AndAnUnknownUsername_IsNotLinked()
    {
        var owner = await ApiSeed.SeedAdminAsync(fixture.Services, AdminRole.Owner);
        await RequestForAsync(
            owner.TelegramId,
            await PlatformBotTests.RegisterCookAsync(fixture.Factory, User(ApiSeed.NextTelegramId(), "Aziza")),
            await PlatformBotTests.RegisterCookAsync(fixture.Factory, User(ApiSeed.NextTelegramId(), "Barno")));
        var botId = NextBotId();

        await DeliverToPlatformAsync(fixture.Factory, ManagedBot(owner.TelegramId, botId, "which_one_bot"));

        Assert.Null(await FindBotAsync(fixture.Services, botId));
        Assert.Contains(await PlatformMessagesAsync(owner.TelegramId), message => message.Field("text")!.Contains("which_one_bot", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ManagedBotToken429_WaitsRetryAfterAndLinks()
    {
        // C3: 429 is not final.
        var cook = await PlatformBotTests.RegisterCookAsync(fixture.Factory, User(ApiSeed.NextTelegramId()));
        var botId = NextBotId();
        Api.Enqueue(PlatformBotId(fixture.Services), "getManagedBotToken", call => call.Field("user_id") == Text(botId), FakeTelegramResponse.TooManyRequests(1));

        await DeliverToPlatformAsync(fixture.Factory, ManagedBot(cook.OwnerTelegramId, botId, "patient_bot"));

        Assert.Equal(cook.CookId, (await WaitForBotAsync(fixture.Services, botId, _ => true)).CookId);
        Assert.Equal(2, Api.CallsTo(PlatformBotId(fixture.Services), "getManagedBotToken").Count(call => call.Field("user_id") == Text(botId)));
    }

    [Fact]
    public async Task ManagedBotToken429LongerThanTheGatewayWaits_Returns500_AndTheRedeliveryLinks()
    {
        // C3: a long retry_after must not drop the update with a 200: Telegram redelivers on 500.
        var cook = await PlatformBotTests.RegisterCookAsync(fixture.Factory, User(ApiSeed.NextTelegramId()));
        var botId = NextBotId();
        Api.Enqueue(PlatformBotId(fixture.Services), "getManagedBotToken", call => call.Field("user_id") == Text(botId), FakeTelegramResponse.TooManyRequests(600));
        var update = ManagedBot(cook.OwnerTelegramId, botId, "slow_bot");
        using var client = fixture.CreateClient();

        using (var first = await PostAsync(client, PlatformBotId(fixture.Services), PlatformSecret(fixture.Services), update, Ct))
        {
            Assert.Equal(HttpStatusCode.InternalServerError, first.StatusCode);
        }

        Assert.Null(await FindBotAsync(fixture.Services, botId));
        using var redelivered = await PostAsync(client, PlatformBotId(fixture.Services), PlatformSecret(fixture.Services), update, Ct);
        Assert.Equal(HttpStatusCode.OK, redelivered.StatusCode);
        Assert.Equal(cook.CookId, (await WaitForBotAsync(fixture.Services, botId, _ => true)).CookId);
    }

    [Fact]
    public async Task TokenReplaced_WithinAMinuteTheBotWorksWithTheNewToken()
    {
        var cook = await PlatformBotTests.RegisterCookAsync(fixture.Factory, User(ApiSeed.NextTelegramId()));
        var botId = NextBotId();
        Api.SetManagedBotToken(botId, NewToken(botId));
        await DeliverToPlatformAsync(fixture.Factory, ManagedBot(cook.OwnerTelegramId, botId, "replace_me_bot"));
        var first = await WaitForBotAsync(fixture.Services, botId, bot => bot.ProfileSyncedAt != null);
        await ReplyToHelpAsync(fixture.Factory, botId, first.WebhookSecret);

        var newToken = NewToken(botId);
        Api.SetManagedBotToken(botId, newToken);
        var watch = Stopwatch.StartNew();
        await DeliverToPlatformAsync(fixture.Factory, ManagedBot(cook.OwnerTelegramId, botId, "replace_me_bot"));
        var refreshed = await WaitForBotAsync(
            fixture.Services, botId, bot => bot.ProfileSyncedAt != null && bot.ProfileSyncedAt > first.ProfileSyncedAt);
        Assert.True(watch.Elapsed < Minute, $"Refreshed after {watch.Elapsed}.");

        Assert.Equal(newToken, Unprotect(fixture.Services, refreshed));
        Assert.Equal(first.WebhookSecret, refreshed.WebhookSecret);
        Assert.Equal(2, Api.CallsTo(botId, "setWebhook").Count);
        Assert.Equal(newToken, Api.CallsTo(botId, "setWebhook")[^1].Token);

        // The cached client of the old token is gone: replies use the new one.
        var reply = await ReplyToHelpAsync(fixture.Factory, botId, refreshed.WebhookSecret);
        Assert.Equal(newToken, reply.Token);
    }

    [Fact]
    public async Task TokenRefresh429LongerThanTheGatewayWaits_IsNotLost()
    {
        // C3, token change: the new token must not be dropped on a long 429.
        var cook = await PlatformBotTests.RegisterCookAsync(fixture.Factory, User(ApiSeed.NextTelegramId()));
        var botId = NextBotId();
        await DeliverToPlatformAsync(fixture.Factory, ManagedBot(cook.OwnerTelegramId, botId, "refresh_bot"));
        await WaitForBotAsync(fixture.Services, botId, bot => bot.ProfileSyncedAt != null);

        var newToken = NewToken(botId);
        Api.SetManagedBotToken(botId, newToken);
        Api.Enqueue(PlatformBotId(fixture.Services), "getManagedBotToken", call => call.Field("user_id") == Text(botId), FakeTelegramResponse.TooManyRequests(600));
        var update = ManagedBot(cook.OwnerTelegramId, botId, "refresh_bot");
        using var client = fixture.CreateClient();

        using (var first = await PostAsync(client, PlatformBotId(fixture.Services), PlatformSecret(fixture.Services), update, Ct))
        {
            Assert.Equal(HttpStatusCode.InternalServerError, first.StatusCode);
        }

        using var redelivered = await PostAsync(client, PlatformBotId(fixture.Services), PlatformSecret(fixture.Services), update, Ct);
        Assert.Equal(HttpStatusCode.OK, redelivered.StatusCode);
        Assert.Equal(newToken, Unprotect(fixture.Services, (await FindBotAsync(fixture.Services, botId))!));
    }

    [Fact]
    public async Task RejectedToken_MarksTheBotRevokedAndAlertsOwners_UntilANewTokenComes()
    {
        var owner = await ApiSeed.SeedAdminAsync(fixture.Services, AdminRole.Owner);
        var cook = await PlatformBotTests.RegisterCookAsync(fixture.Factory, User(ApiSeed.NextTelegramId(), "Gulnora"));
        var botId = NextBotId();
        Api.SetManagedBotToken(botId, NewToken(botId));
        Api.Enqueue(botId, "setWebhook", FakeTelegramResponse.Error(401, "Unauthorized"));

        await DeliverToPlatformAsync(fixture.Factory, ManagedBot(cook.OwnerTelegramId, botId, "revoked_bot"));

        await WaitForBotAsync(fixture.Services, botId, bot => bot.Status == CookBotStatus.TokenRevoked);
        await Api.WaitForAsync(call => call.Method == "sendMessage"
            && call.Field("chat_id") == Text(owner.TelegramId)
            && call.Field("text")!.StartsWith("Gulnora: @revoked_bot", StringComparison.Ordinal));

        await DeliverToPlatformAsync(fixture.Factory, ManagedBot(cook.OwnerTelegramId, botId, "revoked_bot"));

        var row = await WaitForBotAsync(fixture.Services, botId, bot => bot.Status == CookBotStatus.Active && bot.ProfileSyncedAt != null);
        Assert.Equal(cook.CookId, row.CookId);
    }

    [Fact]
    public async Task BotTokens_AppearInNoLogAndNoBotError()
    {
        // The shared host (the one running the workers) logs at Trace into fixture.Logs.
        var cook = await PlatformBotTests.RegisterCookAsync(fixture.Factory, User(ApiSeed.NextTelegramId()));
        var botId = NextBotId();
        var firstToken = NewToken(botId);
        var secondToken = NewToken(botId);
        Api.SetManagedBotToken(botId, firstToken);

        // Failures on the way: 429, a Telegram error, a network error whose message quotes the URL.
        Api.Enqueue(botId, "setMyName", FakeTelegramResponse.TooManyRequests(retryAfter: 1));
        Api.Enqueue(botId, "setMyProfilePhoto", FakeTelegramResponse.Error(400, "Bad Request: PHOTO_INVALID_DIMENSIONS"));
        Api.On(botId, "setMyShortDescription", call => throw new HttpRequestException($"Failed: https://api.telegram.org/bot{call.Token}/setMyShortDescription"));

        await DeliverToPlatformAsync(fixture.Factory, ManagedBot(cook.OwnerTelegramId, botId, "leak_check_bot"));
        await Api.WaitForAsync(call => call.BotId == botId && call.Method == "setMyShortDescription");
        Api.On(botId, "setMyShortDescription", _ => FakeTelegramResponse.Ok(true));

        Api.SetManagedBotToken(botId, secondToken);
        await DeliverToPlatformAsync(fixture.Factory, ManagedBot(cook.OwnerTelegramId, botId, "leak_check_bot"));
        var row = await WaitForBotAsync(fixture.Services, botId, bot => bot.ProfileSyncedAt != null && Unprotect(fixture.Services, bot) == secondToken);
        await ReplyToHelpAsync(fixture.Factory, botId, row.WebhookSecret);

        string[] secrets =
        [
            firstToken, secondToken, firstToken[(firstToken.IndexOf(':', StringComparison.Ordinal) + 1)..],
            secondToken[(secondToken.IndexOf(':', StringComparison.Ordinal) + 1)..], TestSettings.TelegramPlatformBotToken, row.WebhookSecret,
        ];
        Assert.NotEmpty(fixture.Logs.Entries);
        foreach (var entry in fixture.Logs.Entries)
        {
            foreach (var secret in secrets)
            {
                Assert.DoesNotContain(secret, entry, StringComparison.Ordinal);
            }
        }

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        var errors = await db.BotErrors.IgnoreQueryFilters().Where(error => error.BotId == botId).ToListAsync(Ct);
        Assert.Contains(errors, error => error.Method == "setMyProfilePhoto" && error.ErrorCode == 400);
        Assert.Contains(errors, error => error.Method == "setMyShortDescription" && error.ErrorCode == null);
        var stored = string.Join('\n', errors.Select(error => error.Description)
            .Concat(await db.OutboxMessages.Where(message => message.BotId == botId).Select(message => message.LastError ?? "").ToListAsync(Ct))
            .Concat(await db.CookBotSetupSteps.IgnoreQueryFilters().Where(step => step.CookBotId == row.Id).Select(step => step.LastError ?? "").ToListAsync(Ct)));
        foreach (var secret in secrets)
        {
            Assert.DoesNotContain(secret, stored, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("api.telegram.org", stored, StringComparison.Ordinal);
    }

    /// <summary>
    /// Open requests of one creator for several cooks, under each cook's suggested username. Registration no longer
    /// writes owner requests (cook handover §13a.4); <c>BotCreationRequests.FindAsync</c> still settles such a case.
    /// </summary>
    private async Task RequestForAsync(long creatorTelegramId, params RegisteredCook[] cooks)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        foreach (var cook in cooks)
        {
            db.BotCreationRequests.Add(new BotCreationRequest
            {
                CookId = cook.CookId,
                CreatorTelegramId = creatorTelegramId,
                SuggestedUsername = cook.SuggestedUsername,
                ExpiresAt = DateTimeOffset.UtcNow.AddHours(1),
                CreatedAt = DateTimeOffset.UtcNow,
            });
        }

        await db.SaveChangesAsync(Ct);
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

    internal static string Unprotect(IServiceProvider services, CookBot bot) =>
        services.GetRequiredService<IBotTokenProtector>().Unprotect(bot.BotId, bot.TokenEncrypted);

    internal static async Task<TelegramCall> ReplyToHelpAsync(ApiFactory factory, long botId, string secret)
    {
        var user = User(ApiSeed.NextTelegramId());
        using var client = factory.CreateClient();
        (await PostAsync(client, botId, secret, TelegramUpdates.Text(user, "/help"), Ct)).EnsureSuccessStatusCode();
        return (await Outbox.MessagesAsync(factory, botId, user["id"]!.GetValue<long>())).Single();
    }

    private static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);

    private Task<IReadOnlyList<TelegramCall>> PlatformMessagesAsync(long telegramId) =>
        Outbox.MessagesAsync(fixture.Factory, PlatformBotId(fixture.Services), telegramId);

    private static TelegramCall Single(IEnumerable<TelegramCall> calls, string method) => Assert.Single(calls, call => call.Method == method);
}
