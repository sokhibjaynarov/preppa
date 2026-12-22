using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Auth;
using Preppa.Api.Telegram.Provisioning;
using Preppa.Api.Tests.Cooks;
using Preppa.Api.Tests.Seed;
using Preppa.Domain.Cooks;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Telegram.Bots;
using Preppa.Tests.Shared;
using static Preppa.Api.Tests.Telegram.TelegramUpdates;

namespace Preppa.Api.Tests.Telegram;

/// <summary>
/// The bot set-up and a slow Telegram (audit 2026-12-22): each step is applied with no database connection held and no
/// lock taken, so the cook never waits for it; and what the cook changes while a step is on its way still reaches the
/// bot. On a database of its own with no worker (<see cref="IsolatedApi"/>): the tests run the set-up themselves.
/// </summary>
public sealed class BotProvisioningTests(IsolatedApi api) : IClassFixture<IsolatedApi>
{
    /// <summary>Longer than any request here should take, far shorter than a request that waits for the held call.</summary>
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(10);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- a slow Telegram ----

    [Fact]
    public async Task SlowStep_HoldsNoConnection_AndTheCookDoesNotWaitForIt()
    {
        var cook = await UnsyncedCookAsync();
        var held = api.Telegram.Hold(cook.BotId, "setMyName", _ => true);
        var setUp = SetUpAsync(cook.BotId);
        await CalledAsync(cook.BotId, "setMyName", times: 1);

        Assert.Equal(0, await api.OpenTransactionsAsync());

        // The cook's own /start and first screen write to and read the rows the set-up works on.
        using var bot = api.Factory.CreateClient();
        using var panel = CookClient(cook);
        using var start = await PostAsync(bot, cook.BotId, cook.WebhookSecret, Text(User(cook.OwnerTelegramId), "/start"), Ct).WaitAsync(Soon, Ct);
        Assert.Equal(HttpStatusCode.OK, start.StatusCode);
        using var today = await panel.GetAsync(new Uri("/api/cook/today", UriKind.Relative), Ct).WaitAsync(Soon, Ct);
        Assert.Equal(HttpStatusCode.OK, today.StatusCode);

        held.SetResult(null);
        Assert.True(await setUp);
        Assert.NotNull((await BotAsync(cook.BotId)).ProfileSyncedAt);
    }

    [Fact]
    public async Task SlowPhoto_HoldsNoConnection()
    {
        // The photo step also reads and writes the database (cooks.photo_key) and R2 on its way.
        var cook = await UnsyncedCookAsync();
        await api.WithDbAsync(db => db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).Where(row => row.Id == cook.CookId)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.PhotoFileId, "registration-photo"), Ct));
        var held = api.Telegram.Hold(cook.BotId, "setMyProfilePhoto", _ => true);
        var setUp = SetUpAsync(cook.BotId);
        await CalledAsync(cook.BotId, "setMyProfilePhoto", times: 1);

        Assert.Equal(0, await api.OpenTransactionsAsync());

        held.SetResult(null);
        Assert.True(await setUp);
    }

    [Fact]
    public async Task SlowGetMe_HoldsNoConnection_AndTheAnswerIsStored()
    {
        var cook = await UnsyncedCookAsync();
        var held = api.Telegram.Hold(cook.BotId, "getMe", _ => true);
        var setUp = SetUpAsync(cook.BotId);
        await CalledAsync(cook.BotId, "getMe", times: 1);

        Assert.Equal(0, await api.OpenTransactionsAsync());
        Assert.Null((await BotAsync(cook.BotId)).ProfileSyncedAt);

        held.SetResult(null);
        Assert.True(await setUp);
        var row = await BotAsync(cook.BotId);
        Assert.NotNull(row.ProfileSyncedAt);
        Assert.False(row.HasMainWebApp);
    }

    // ---- a change while a step is on its way ----

    [Fact]
    public async Task NameChangedWhileTheOldOneIsOnItsWay_ReachesTheBot()
    {
        var cook = await UnsyncedCookAsync();
        var held = api.Telegram.Hold(cook.BotId, "setMyName", _ => true);
        var setUp = SetUpAsync(cook.BotId);
        await CalledAsync(cook.BotId, "setMyName", times: 1);

        using var panel = CookClient(cook);
        var change = panel.PatchAsJsonAsync("/api/cook/bot-profile", new { name = "Yangi nom" }, Ct);

        // Answered while the old name is still on its way (it never waits for Telegram).
        using var response = await change.WaitAsync(Soon, Ct);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        held.SetResult(null);
        await setUp;
        Assert.True(await SetUpAsync(cook.BotId));
        Assert.Equal("Yangi nom", api.Telegram.CallsTo(cook.BotId, "setMyName")[^1].Field("name"));
        Assert.NotNull((await BotAsync(cook.BotId)).ProfileSyncedAt);
    }

    [Fact]
    public async Task PhotoChangedWhileTheOldOneIsOnItsWay_ReachesTheBot()
    {
        var cook = await UnsyncedCookAsync();
        using var panel = CookClient(cook);
        await PutPhotoAsync(panel, 900, 900);
        var held = api.Telegram.Hold(cook.BotId, "setMyProfilePhoto", _ => true);
        var setUp = SetUpAsync(cook.BotId);
        await CalledAsync(cook.BotId, "setMyProfilePhoto", times: 1);

        await PutPhotoAsync(panel, 900, 450).WaitAsync(Soon, Ct);

        held.SetResult(null);
        await setUp;
        Assert.True(await SetUpAsync(cook.BotId));
        using var last = SkiaSharp.SKCodec.Create(
            new MemoryStream(Assert.Single(api.Telegram.CallsTo(cook.BotId, "setMyProfilePhoto")[^1].FileContents)));
        Assert.Equal((800, 400), (last.Info.Width, last.Info.Height));
    }

    [Fact]
    public async Task ChangeWhileTheLastAnswerIsOnItsWay_KeepsTheBotUnsynced()
    {
        // Every step is done and getMe is asked: a name saved now must not be covered by "all set up".
        var cook = await UnsyncedCookAsync();
        var held = api.Telegram.Hold(cook.BotId, "getMe", _ => true);
        var setUp = SetUpAsync(cook.BotId);
        await CalledAsync(cook.BotId, "getMe", times: 1);

        using var panel = CookClient(cook);
        using var response = await panel.PatchAsJsonAsync("/api/cook/bot-profile", new { name = "Oxirgi nom" }, Ct).WaitAsync(Soon, Ct);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        held.SetResult(null);
        Assert.False(await setUp);
        Assert.Null((await BotAsync(cook.BotId)).ProfileSyncedAt);
        Assert.True(await SetUpAsync(cook.BotId));
        Assert.Equal("Oxirgi nom", api.Telegram.CallsTo(cook.BotId, "setMyName")[^1].Field("name"));
    }

    // ---- a refused token ----

    [Fact]
    public async Task RefusedToken_StopsTheSetUp_MarksTheBotOnce_AndTellsTheOwners()
    {
        var owner = await ApiSeed.SeedAdminAsync(api.Services, AdminRole.Owner);
        var cook = await UnsyncedCookAsync();
        api.Telegram.Revoke(cook.BotToken);

        Assert.False(await SetUpAsync(cook.BotId));
        Assert.False(await SetUpAsync(cook.BotId));

        Assert.Equal(CookBotStatus.TokenRevoked, (await BotAsync(cook.BotId)).Status);
        Assert.Empty(api.Telegram.CallsTo(cook.BotId, "setMyName"));
        var toOwner = await api.WithDbAsync(db => db.OutboxMessages.AsNoTracking()
            .Where(message => message.ChatId == owner.TelegramId).Select(message => message.Payload).ToListAsync(Ct));
        Assert.Single(toOwner, payload => payload!.Contains($"cook_{cook.BotId}_bot", StringComparison.Ordinal));
    }

    [Fact]
    public async Task OldTokensRefusal_DoesNotRevokeABotThatGotANewToken()
    {
        var cook = await UnsyncedCookAsync();
        var held = api.Telegram.Hold(cook.BotId, "setWebhook", _ => true);
        var setUp = SetUpAsync(cook.BotId);
        await CalledAsync(cook.BotId, "setWebhook", times: 1);

        var fresh = ApiSeed.NewBotToken(cook.BotId);
        api.Telegram.Revoke(cook.BotToken);
        api.Telegram.SetManagedBotToken(cook.BotId, fresh);
        using var owner = api.Factory.CreateClient();
        owner.DefaultRequestHeaders.Authorization = Bearer(await Owner.StatsSeed.AdminTokenAsync(api.Services, AdminRole.Owner));
        using var refresh = await owner
            .PostAsync(new Uri($"/api/admin/cooks/{cook.CookId}/bot/refresh-token", UriKind.Relative), null, Ct).WaitAsync(Soon, Ct);
        Assert.Equal(HttpStatusCode.Accepted, refresh.StatusCode);

        held.SetResult(FakeTelegramResponse.Error(401, "Unauthorized"));
        await setUp;
        Assert.True(await SetUpAsync(cook.BotId));

        Assert.Equal(CookBotStatus.Active, (await BotAsync(cook.BotId)).Status);
        Assert.Equal(fresh, api.Telegram.CallsTo(cook.BotId, "setWebhook")[^1].Token);
    }

    [Fact]
    public async Task RefusedPlatformBot_DoesNotRevokeTheCooksBot()
    {
        // The registration photo is a file of the platform bot: its 401 says nothing about the cook's bot.
        var cook = await UnsyncedCookAsync();
        var fileId = "file-" + cook.BotId;
        await api.WithDbAsync(db => db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).Where(row => row.Id == cook.CookId)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.PhotoFileId, fileId), Ct));
        api.Telegram.Enqueue(PlatformBotId(api.Services), "getFile", call => call.Field("file_id") == fileId, FakeTelegramResponse.Error(401, "Unauthorized"));

        Assert.False(await SetUpAsync(cook.BotId));

        Assert.Equal(CookBotStatus.Active, (await BotAsync(cook.BotId)).Status);
        var steps = await StepsAsync(cook.CookId);
        var photo = steps.Single(step => step.Kind == BotSetupStepKind.Photo);
        Assert.Null(photo.DoneAt);
        Assert.StartsWith("401", photo.LastError, StringComparison.Ordinal);
        Assert.All(steps.Where(step => step.Kind != BotSetupStepKind.Photo), step => Assert.NotNull(step.DoneAt));
    }

    // ---- a stop in the middle ----

    [Fact]
    public async Task StopWhileAStepIsOnItsWay_LeavesItOpen_AndItIsTriedAgainSoon()
    {
        var cook = await UnsyncedCookAsync();
        _ = api.Telegram.Hold(cook.BotId, "setMyName", _ => true);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var setUp = SetUpAsync(cook.BotId, stop.Token);
        await CalledAsync(cook.BotId, "setMyName", times: 1);

        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => setUp);

        var steps = await StepsAsync(cook.CookId);
        Assert.NotNull(steps.Single(step => step.Kind == BotSetupStepKind.Webhook).DoneAt); // done before the stop: kept
        var name = steps.Single(step => step.Kind == BotSetupStepKind.Name);
        Assert.Null(name.DoneAt);
        Assert.True(name.NextAttemptAt <= DateTimeOffset.UtcNow + BotProvisioner.StepLease, $"Tried again only at {name.NextAttemptAt:O}.");
        Assert.Null((await BotAsync(cook.BotId)).ProfileSyncedAt);
    }

    // ---- helpers ----

    /// <summary>A cook whose bot is active and has every set-up step to do.</summary>
    private async Task<SeededCook> UnsyncedCookAsync()
    {
        var cook = await ApiSeed.SeedCookAsync(api.Services);
        await api.WithDbAsync(db => db.CookBots.IgnoreQueryFilters([TenantFilter.Name]).Where(bot => bot.BotId == cook.BotId)
            .ExecuteUpdateAsync(set => set.SetProperty(bot => bot.ProfileSyncedAt, (DateTimeOffset?)null), Ct));
        return cook;
    }

    /// <summary>One round of the set-up worker for this bot.</summary>
    private async Task<bool> SetUpAsync(long botId, CancellationToken? cancellationToken = null)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<BotProvisioner>().ProvisionAsync(botId, cancellationToken ?? Ct);
    }

    private async Task CalledAsync(long botId, string method, int times)
    {
        var until = DateTime.UtcNow.AddSeconds(15);
        while (api.Telegram.CallsTo(botId, method).Count < times)
        {
            Assert.True(DateTime.UtcNow < until, $"{method} was not called {times} times.");
            await Task.Delay(25, Ct);
        }
    }

    private static async Task PutPhotoAsync(HttpClient panel, int width, int height)
    {
        using var form = new MultipartFormDataContent { { new ByteArrayContent(CookApi.Jpeg(width, height)), "file", "me.jpg" } };
        using var response = await panel.PutAsync(new Uri("/api/cook/photo", UriKind.Relative), form, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private HttpClient CookClient(SeededCook cook)
    {
        var client = api.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = Bearer(api.Services.GetRequiredService<JwtIssuer>()
            .IssueMiniApp(cook.OwnerUserId, cook.OwnerTelegramId, cook.CookId, cook.BotId, [Roles.Customer, Roles.Cook]).Token);
        return client;
    }

    private Task<CookBot> BotAsync(long botId) => api.WithDbAsync(db =>
        db.CookBots.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking().SingleAsync(bot => bot.BotId == botId, Ct));

    private Task<List<CookBotSetupStep>> StepsAsync(long cookId) => api.WithDbAsync(db =>
        db.CookBotSetupSteps.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking().Where(step => step.CookId == cookId).ToListAsync(Ct));
}
