using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Telegram.Provisioning;
using Oshpazim.Api.Tests.Seed;
using Oshpazim.Domain.Cooks;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Tests.Shared;
using static Oshpazim.Api.Tests.Telegram.TelegramUpdates;

namespace Oshpazim.Api.Tests.Telegram;

/// <summary>
/// A new public domain (<c>Telegram:WebhookBaseUrl</c>, <c>Telegram:MiniAppUrl</c>) reaches cook bots that were set up
/// with the old one: their webhook and Mini App menu button steps are reopened. Each test reopens its own bots only:
/// the shared host's URLs stay the same for the whole run.
/// </summary>
public sealed class BotLinksReconcilerTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private FakeTelegramApi Api => fixture.Factory.Telegram;

    private static readonly BotLinks Links = new("https://api.example.test", "https://app.example.test/", BotLinksReconciler.CommandList);

    [Fact]
    public void NeedsReopen_FirstStart_IsFalse() =>
        Assert.False(BotLinksReconciler.NeedsReopen(null, Links));

    [Fact]
    public void NeedsReopen_SameLinks_IsFalse() =>
        Assert.False(BotLinksReconciler.NeedsReopen(Links with { }, Links));

    [Fact]
    public void NeedsReopen_ChangedMiniAppUrl_IsTrue() =>
        Assert.True(BotLinksReconciler.NeedsReopen(Links, Links with { MiniAppUrl = "https://app.other.test/" }));

    [Fact]
    public void StepsToReopen_ValueStoredBeforeTheCommandList_ReopensOnlyTheCommands() =>
        Assert.Equal([BotSetupStepKind.Commands], BotLinksReconciler.StepsToReopen(Links with { Commands = null }, Links));

    [Fact]
    public void StepsToReopen_ChangedUrlAndCommands_ReopensBoth() =>
        Assert.Equal(
            [BotSetupStepKind.Webhook, BotSetupStepKind.MenuButton, BotSetupStepKind.Commands],
            BotLinksReconciler.StepsToReopen(Links with { WebhookBaseUrl = "https://api.old.test", Commands = "start,menu,orders,help" }, Links));

    [Fact]
    public void StepsToReopen_FirstStartOrSame_ReopensNothing()
    {
        Assert.Empty(BotLinksReconciler.StepsToReopen(null, Links));
        Assert.Empty(BotLinksReconciler.StepsToReopen(Links with { }, Links));
    }

    [Fact]
    public void CommandList_HasLanguage() =>
        Assert.Equal("start,menu,orders,language,help", BotLinksReconciler.CommandList);

    [Fact]
    public async Task NewBot_CommandMenu_HasLanguage_InBothLanguages()
    {
        var botId = await CreateSyncedBotAsync("lang_menu_bot");

        var menus = Api.CallsTo(botId, "setMyCommands");
        Assert.Equal(2, menus.Count);
        Assert.All(menus, menu => Assert.Equal(
            ["start", "menu", "orders", "language", "help"],
            menu.Json("commands")!.AsArray().Select(command => command!["command"]!.GetValue<string>())));
    }

    [Fact]
    public async Task Reopen_Commands_ResendsTheCommandMenuOnly()
    {
        var botId = await CreateSyncedBotAsync("recommand_bot");
        Assert.Equal(2, Api.CallsTo(botId, "setMyCommands").Count);

        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<BotLinksReconciler>().ReopenAsync([botId], [BotSetupStepKind.Commands], Ct);
        }

        await WaitForAsync(() => Api.CallsTo(botId, "setMyCommands").Count == 4);
        await ManagedBotTests.WaitForBotAsync(fixture.Services, botId, row => row.ProfileSyncedAt != null);
        Assert.Single(Api.CallsTo(botId, "setWebhook"));
        Assert.Single(Api.CallsTo(botId, "setChatMenuButton"));
    }

    [Fact]
    public async Task Reopen_ActiveBot_ResendsWebhookAndMenuButton()
    {
        var botId = await CreateSyncedBotAsync("relink_active_bot");
        var cookBot = await ManagedBotTests.FindBotAsync(fixture.Services, botId);
        var nameDoneAt = (await StepsAsync(cookBot!.Id)).Single(step => step.Kind == BotSetupStepKind.Name).DoneAt;
        Assert.Single(Api.CallsTo(botId, "setWebhook"));
        Assert.Single(Api.CallsTo(botId, "setChatMenuButton"));

        await ReopenAsync(botId);
        await WaitForAsync(() => Api.CallsTo(botId, "setChatMenuButton").Count == 2);
        await ManagedBotTests.WaitForBotAsync(fixture.Services, botId, row => row.ProfileSyncedAt != null);

        Assert.Equal(2, Api.CallsTo(botId, "setWebhook").Count);
        Assert.Single(Api.CallsTo(botId, "setMyName"));
        var steps = await StepsAsync(cookBot.Id);
        Assert.All(steps, step => Assert.NotNull(step.DoneAt));
        Assert.Equal(nameDoneAt, steps.Single(step => step.Kind == BotSetupStepKind.Name).DoneAt);
    }

    [Fact]
    public async Task Reopen_InactiveBot_OpensStepsButSendsNothing()
    {
        var botId = await CreateSyncedBotAsync("relink_disabled_bot");
        await SetStatusAsync(botId, CookBotStatus.Disabled);

        await ReopenAsync(botId);
        await Task.Delay(TimeSpan.FromSeconds(3), Ct);

        var cookBot = await ManagedBotTests.FindBotAsync(fixture.Services, botId);
        var steps = await StepsAsync(cookBot!.Id);
        Assert.Null(steps.Single(step => step.Kind == BotSetupStepKind.Webhook).DoneAt);
        Assert.Null(steps.Single(step => step.Kind == BotSetupStepKind.MenuButton).DoneAt);
        Assert.Single(Api.CallsTo(botId, "setWebhook"));
    }

    [Fact]
    public async Task Reconcile_SameLinks_DoesNotReopen()
    {
        var botId = await CreateSyncedBotAsync("relink_same_bot");

        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<BotLinksReconciler>().ReconcileAsync(Ct);
        }

        var cookBot = await ManagedBotTests.FindBotAsync(fixture.Services, botId);
        Assert.NotNull(cookBot!.ProfileSyncedAt);
        Assert.All(await StepsAsync(cookBot.Id), step => Assert.NotNull(step.DoneAt));
        Assert.Single(Api.CallsTo(botId, "setWebhook"));
    }

    private async Task<long> CreateSyncedBotAsync(string username)
    {
        var cook = await PlatformBotTests.RegisterCookAsync(fixture.Factory, User(ApiSeed.NextTelegramId()));
        var botId = ManagedBotTests.NextBotId();
        Api.SetManagedBotToken(botId, ManagedBotTests.NewToken(botId));
        await ManagedBotTests.DeliverToPlatformAsync(fixture.Factory, ManagedBot(cook.OwnerTelegramId, botId, username));
        await ManagedBotTests.WaitForBotAsync(fixture.Services, botId, row => row.ProfileSyncedAt != null);
        return botId;
    }

    private async Task ReopenAsync(long botId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<BotLinksReconciler>().ReopenAsync([botId], Ct);
    }

    private async Task SetStatusAsync(long botId, CookBotStatus status)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().CookBots.IgnoreQueryFilters()
            .Where(row => row.BotId == botId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.Status, status), Ct);
    }

    private async Task<List<CookBotSetupStep>> StepsAsync(long cookBotId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().CookBotSetupSteps.IgnoreQueryFilters()
            .AsNoTracking().Where(step => step.CookBotId == cookBotId).ToListAsync(Ct);
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out waiting for the bot to be set up again.");
            await Task.Delay(100, Ct);
        }
    }
}
