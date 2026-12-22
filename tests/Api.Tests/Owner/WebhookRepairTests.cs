using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Owner;
using Preppa.Api.Telegram.Provisioning;
using Preppa.Api.Tests.Seed;
using Preppa.Domain.Cooks;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Tests.Shared;
using static Preppa.Api.Tests.Telegram.TelegramUpdates;

namespace Preppa.Api.Tests.Owner;

/// <summary>
/// What the 5-minute check does about what it finds (audit 2026-12-22): a dead token stops the bot and tells the owners, a
/// webhook that points elsewhere is set again, and the Main Mini App the cook turned on later is noticed. On a database of
/// its own with no worker (<see cref="IsolatedApi"/>).
/// </summary>
public sealed class WebhookRepairTests(IsolatedApi api) : IClassFixture<IsolatedApi>
{
    private const string Elsewhere = "https://elsewhere.test/hook";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private long PlatformId => PlatformBotId(api.Services);

    // ---- a dead token ----

    [Fact]
    public async Task RefusedToken_StopsTheBot_AndTheOwnersHearOnce()
    {
        var owner = await ApiSeed.SeedAdminAsync(api.Services, AdminRole.Owner);
        var cook = await ApiSeed.SeedCookAsync(api.Services);
        api.Telegram.Revoke(cook.BotToken);

        await CheckAsync(cook.BotId, owner);
        var asked = api.Telegram.Calls.Count(call => call.BotId == cook.BotId);
        await CheckAsync(cook.BotId, owner);

        Assert.Equal(CookBotStatus.TokenRevoked, (await BotAsync(cook.BotId)).Status);
        Assert.Single(await MessagesAsync(owner), text => text.Contains(Username(cook), StringComparison.Ordinal));
        Assert.Equal(asked, api.Telegram.Calls.Count(call => call.BotId == cook.BotId)); // a stopped bot is not asked again
        var check = await api.WithDbAsync(db => db.WebhookChecks.AsNoTracking().SingleAsync(row => row.BotId == cook.BotId, Ct));
        Assert.StartsWith("401", check.CheckError, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OneRefusedCall_WithAGoodStoredToken_LeavesTheBotRunning()
    {
        var owner = await ApiSeed.SeedAdminAsync(api.Services, AdminRole.Owner);
        var cook = await ApiSeed.SeedCookAsync(api.Services);
        api.Telegram.Enqueue(cook.BotId, "getWebhookInfo", FakeTelegramResponse.Error(401, "Unauthorized"));

        await CheckAsync(cook.BotId, owner);

        Assert.Equal(CookBotStatus.Active, (await BotAsync(cook.BotId)).Status);
        Assert.Empty(await MessagesAsync(owner));
    }

    // ---- a webhook that points elsewhere ----

    [Theory]
    [InlineData(Elsewhere)]
    [InlineData("")] // deleted: Telegram then reports an empty address
    public async Task MovedWebhook_IsSetAgain_AndTheOwnersHearOnceInAWhile(string found)
    {
        var owner = await ApiSeed.SeedAdminAsync(api.Services, AdminRole.Owner);
        var cook = await ApiSeed.SeedCookAsync(api.Services);
        api.Telegram.On(cook.BotId, "getWebhookInfo", _ => Info(found));

        Assert.Equal([cook.BotId], await CheckAsync(cook.BotId, owner));

        Assert.Null((await BotAsync(cook.BotId)).ProfileSyncedAt);
        Assert.True(await SetUpAsync(cook.BotId));
        var set = Assert.Single(api.Telegram.CallsTo(cook.BotId, "setWebhook"));
        Assert.Equal(Expected(cook.BotId), set.Field("url"));
        Assert.Equal(cook.WebhookSecret, set.Field("secret_token"));

        // Moved again five minutes later: set again, no second message.
        Assert.Empty(await CheckAsync(cook.BotId, owner));
        Assert.True(await SetUpAsync(cook.BotId));
        Assert.Equal(2, api.Telegram.CallsTo(cook.BotId, "setWebhook").Count);
        Assert.Single(await MessagesAsync(owner), text => text.Contains(Username(cook), StringComparison.Ordinal));
    }

    [Fact]
    public async Task WebhookNotSetYet_IsNotReportedAsMoved()
    {
        // A new bot (or a new domain): its webhook step is still to be done, so another address is expected.
        var owner = await ApiSeed.SeedAdminAsync(api.Services, AdminRole.Owner);
        var cook = await ApiSeed.SeedCookAsync(api.Services);
        var due = DateTimeOffset.UtcNow.AddMinutes(7);
        await OpenWebhookStepAsync(cook, due);
        api.Telegram.On(cook.BotId, "getWebhookInfo", _ => Info(""));

        Assert.Empty(await CheckAsync(cook.BotId, owner));

        Assert.Empty(await MessagesAsync(owner));
        var step = await api.WithDbAsync(db => db.CookBotSetupSteps.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .SingleAsync(row => row.CookId == cook.CookId && row.Kind == BotSetupStepKind.Webhook, Ct));
        Assert.Equal(due, step.NextAttemptAt, TimeSpan.FromMilliseconds(1)); // its own retry time stays
    }

    [Fact]
    public async Task MovedWebhookOfThePlatformBot_IsSetAgainAtOnce()
    {
        var owner = await ApiSeed.SeedAdminAsync(api.Services, AdminRole.Owner);
        api.Telegram.Enqueue(PlatformId, "getWebhookInfo", Info(Elsewhere));
        var before = api.Telegram.CallsTo(PlatformId, "setWebhook").Count;

        Assert.Equal([PlatformId], await CheckAsync(PlatformId, owner));

        var set = api.Telegram.CallsTo(PlatformId, "setWebhook").Skip(before).Single();
        Assert.Equal(Expected(PlatformId), set.Field("url"));
        Assert.Equal(PlatformSecret(api.Services), set.Field("secret_token"));
        Assert.Contains("managed_bot", set.Field("allowed_updates"), StringComparison.Ordinal);
        Assert.Single(await MessagesAsync(owner));
    }

    // ---- the Main Mini App ----

    [Fact]
    public async Task MainMiniAppTurnedOnInBotFather_IsNoticed_AndSoIsTurningItOff()
    {
        var owner = await ApiSeed.SeedAdminAsync(api.Services, AdminRole.Owner);
        var cook = await ApiSeed.SeedCookAsync(api.Services);
        api.Telegram.On(cook.BotId, "getWebhookInfo", _ => Info(Expected(cook.BotId)));
        var on = true;
        api.Telegram.On(cook.BotId, "getMe", _ => Me(cook.BotId, on));

        await CheckAsync(cook.BotId, owner);
        Assert.True((await BotAsync(cook.BotId)).HasMainWebApp);

        on = false;
        await CheckAsync(cook.BotId, owner);
        Assert.False((await BotAsync(cook.BotId)).HasMainWebApp);
        Assert.Empty(await MessagesAsync(owner));
    }

    // ---- helpers ----

    private Task<IReadOnlyList<long>> CheckAsync(long botId, SeededAdmin owner) =>
        api.Services.GetRequiredService<WebhookHealthCheckJob>().RunOnceAsync([botId], [owner.TelegramId], Ct);

    private async Task<bool> SetUpAsync(long botId)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<BotProvisioner>().ProvisionAsync(botId, Ct);
    }

    private Task OpenWebhookStepAsync(SeededCook cook, DateTimeOffset due) => api.WithDbAsync(async db =>
    {
        var bot = await db.CookBots.IgnoreQueryFilters([TenantFilter.Name]).SingleAsync(row => row.BotId == cook.BotId, Ct);
        bot.ProfileSyncedAt = null;
        db.CookBotSetupSteps.Add(new CookBotSetupStep
        {
            CookId = cook.CookId, CookBotId = bot.Id, Kind = BotSetupStepKind.Webhook, Attempts = 3, NextAttemptAt = due, LastError = "502: Bad Gateway",
        });
        return await db.SaveChangesAsync(Ct);
    });

    private static string Expected(long botId) => $"{ApiFactory.WebhookBaseUrl}/tg/{botId.ToString(CultureInfo.InvariantCulture)}";

    private static string Username(SeededCook cook) => $"@cook_{cook.BotId.ToString(CultureInfo.InvariantCulture)}_bot";

    private static FakeTelegramResponse Info(string url) => FakeTelegramResponse.Ok(new JsonObject
    {
        ["url"] = url, ["has_custom_certificate"] = false, ["pending_update_count"] = 0,
    });

    private static FakeTelegramResponse Me(long botId, bool hasMainWebApp) => FakeTelegramResponse.Ok(new JsonObject
    {
        ["id"] = botId,
        ["is_bot"] = true,
        ["first_name"] = "Bot",
        ["username"] = "bot",
        ["can_join_groups"] = true,
        ["can_read_all_group_messages"] = false,
        ["supports_inline_queries"] = false,
        ["can_connect_to_business"] = false,
        ["has_main_web_app"] = hasMainWebApp,
        ["can_manage_bots"] = false,
    });

    private Task<CookBot> BotAsync(long botId) => api.WithDbAsync(db =>
        db.CookBots.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking().SingleAsync(bot => bot.BotId == botId, Ct));

    /// <summary>What the platform bot has queued for this owner (nothing is sent: no worker runs).</summary>
    private async Task<List<string>> MessagesAsync(SeededAdmin owner)
    {
        var payloads = await api.WithDbAsync(db => db.OutboxMessages.AsNoTracking()
            .Where(message => message.ChatId == owner.TelegramId).OrderBy(message => message.Id).Select(message => message.Payload!).ToListAsync(Ct));
        return [.. payloads.Select(payload => JsonNode.Parse(payload)!["text"]!.GetValue<string>())];
    }
}
