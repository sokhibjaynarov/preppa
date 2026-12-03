using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Tests.Seed;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Tests.Shared;
using static Oshpazim.Api.Tests.Telegram.TelegramUpdates;

namespace Oshpazim.Api.Tests.Telegram;

/// <summary>SPEC "Texnik qoidalar": per-bot secret, each (bot id, update id) handled once.</summary>
public sealed class WebhookTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private FakeTelegramApi Api => fixture.Factory.Telegram;

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-secret")]
    public async Task PlatformWebhook_WithoutItsSecret_Returns401(string? secret)
    {
        using var client = fixture.CreateClient();
        var user = User(ApiSeed.NextTelegramId());

        using var response = await PostAsync(client, PlatformBotId(fixture.Services), secret, Text(user, "/start"), Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.DoesNotContain(Api.CallsTo("sendMessage"), call => call.Field("chat_id") == user["id"]!.ToString());
    }

    [Fact]
    public async Task PlatformWebhook_DoesNotAcceptACookBotSecret()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        using var client = fixture.CreateClient();

        using var response = await PostAsync(
            client, PlatformBotId(fixture.Services), cook.WebhookSecret, Text(User(ApiSeed.NextTelegramId()), "/help"), Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task CookWebhook_DoesNotAcceptThePlatformSecret()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        using var client = fixture.CreateClient();

        using var response = await PostAsync(
            client, cook.BotId, PlatformSecret(fixture.Services), Text(User(ApiSeed.NextTelegramId()), "/help"), Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task SameUpdateDeliveredTwice_IsHandledOnce()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var user = User(ApiSeed.NextTelegramId());
        var update = Text(user, "/help");
        using var client = fixture.CreateClient();

        using var first = await PostAsync(client, cook.BotId, cook.WebhookSecret, update, Ct);
        using var second = await PostAsync(client, cook.BotId, cook.WebhookSecret, update, Ct);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Single(Replies(cook.BotId, user));
        Assert.Equal(1, await ReceivedAsync(cook.BotId, update["update_id"]!.GetValue<long>()));
    }

    [Fact]
    public async Task SameUpdateIdOnTwoBots_IsHandledByBoth()
    {
        var first = await ApiSeed.SeedCookAsync(fixture.Services);
        var second = await ApiSeed.SeedCookAsync(fixture.Services);
        var user = User(ApiSeed.NextTelegramId());
        var updateId = NextUpdateId();
        using var client = fixture.CreateClient();

        using var a = await PostAsync(client, first.BotId, first.WebhookSecret, Text(user, "/help", updateId), Ct);
        using var b = await PostAsync(client, second.BotId, second.WebhookSecret, Text(user, "/help", updateId), Ct);

        Assert.Single(Replies(first.BotId, user));
        Assert.Single(Replies(second.BotId, user));
    }

    [Fact]
    public async Task HandlerFailure_Returns500_AndTheRedeliveryIsHandled()
    {
        // getManagedBotToken answering 5xx is not final: the update must come back.
        var cook = await PlatformBotTests.RegisterCookAsync(fixture.Factory, User(ApiSeed.NextTelegramId()));
        var botId = ApiSeed.NextTelegramId() + 90_000_000;
        Api.Enqueue(
            PlatformBotId(fixture.Services),
            "getManagedBotToken",
            call => call.Field("user_id") == botId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            FakeTelegramResponse.Error(502, "Bad Gateway"));
        var update = ManagedBot(cook.OwnerTelegramId, botId, "late_bot");
        using var client = fixture.CreateClient();

        using var failed = await PostAsync(client, PlatformBotId(fixture.Services), PlatformSecret(fixture.Services), update, Ct);
        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        Assert.Equal(0, await ReceivedAsync(PlatformBotId(fixture.Services), update["update_id"]!.GetValue<long>()));

        using var redelivered = await PostAsync(client, PlatformBotId(fixture.Services), PlatformSecret(fixture.Services), update, Ct);
        Assert.Equal(HttpStatusCode.OK, redelivered.StatusCode);

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        Assert.True(await db.CookBots.IgnoreQueryFilters().AnyAsync(bot => bot.BotId == botId && bot.CookId == cook.CookId, Ct));
    }

    private IEnumerable<TelegramCall> Replies(long botId, System.Text.Json.Nodes.JsonObject user) =>
        Api.CallsTo(botId, "sendMessage").Where(call => call.Field("chat_id") == user["id"]!.ToString());

    private async Task<int> ReceivedAsync(long botId, long updateId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        return await db.ReceivedUpdates.CountAsync(update => update.BotId == botId && update.UpdateId == updateId, Ct);
    }
}
