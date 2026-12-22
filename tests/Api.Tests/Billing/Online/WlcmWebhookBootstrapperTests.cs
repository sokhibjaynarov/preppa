using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Billing.Online;
using Preppa.Domain.Platform;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Api.Tests.Billing.Online;

/// <summary>
/// Step 19c: on start the API registers its webhook at WLCM once and remembers it in <c>settings.wlcm_webhook</c>
/// (id, URL, SHA-256 of the secret). A new URL (a dev tunnel) or a new secret replaces only the webhook stored there:
/// a partner has at most 3, shared with the other environments. A webhook of ours whose id never got here (WLCM made it,
/// its answer was lost) is found by its URL and does not stay as a second one. A failing WLCM never stops the start.
/// </summary>
[Collection(BillingCollection.Name)]
public sealed class WlcmWebhookBootstrapperTests : IAsyncLifetime
{
    private const string Url = ApiFactory.WebhookBaseUrl + "/wlcm/webhook";

    private readonly ApiPostgresFixture fixture;
    private string? savedSetting;

    public WlcmWebhookBootstrapperTests(ApiPostgresFixture fixture)
    {
        this.fixture = fixture;
        fixture.Factory.Wlcm.ClearScripted();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private FakeWlcmApi Wlcm => fixture.Factory.Wlcm;

    private WlcmWebhookBootstrapper Bootstrapper => fixture.Services.GetRequiredService<WlcmWebhookBootstrapper>();

    public async ValueTask InitializeAsync()
    {
        savedSetting = await ReadSettingAsync(fixture.Services);
        await WriteSettingAsync(fixture.Services, null);
        Wlcm.ClearWebhooks();
    }

    public async ValueTask DisposeAsync()
    {
        await WriteSettingAsync(fixture.Services, savedSetting);
        Wlcm.ClearWebhooks();
        Wlcm.ClearScripted();
    }

    [Fact]
    public async Task Ensure_RegistersOnce()
    {
        var before = Wlcm.Requests.Count;
        await Bootstrapper.EnsureAsync(Ct);
        await Bootstrapper.EnsureAsync(Ct);

        var webhook = Assert.Single(Wlcm.Webhooks);
        Assert.Equal((Url, TestSettings.WlcmWebhookSecret), (webhook.Url, webhook.SecretKey));
        // The shared fake keeps every request of the run: count only this test's.
        Assert.Single(Wlcm.Requests.Skip(before), request => request is { Method: "POST", Path: FakeWlcmApi.WebhooksPath });
        Assert.Equal(new WlcmWebhookSetting(webhook.Id, Url, Hash(TestSettings.WlcmWebhookSecret)), await StoredAsync(fixture.Services));
    }

    [Fact]
    public async Task Ensure_SecretChanged_ReplacesOwnOnly()
    {
        var foreign = Wlcm.AddWebhook("https://stg.preppa.test/wlcm/webhook", "someone-elses-secret");
        var old = Wlcm.AddWebhook(Url, "the-old-secret");
        await StoreAsync(new WlcmWebhookSetting(old.Id, Url, Hash("the-old-secret")));

        await Bootstrapper.EnsureAsync(Ct);

        AssertReplaced(old, foreign);
    }

    [Fact]
    public async Task Ensure_UrlChanged_ReplacesOwnOnly()
    {
        const string oldUrl = "https://old-tunnel.trycloudflare.com/wlcm/webhook";
        var foreign = Wlcm.AddWebhook("https://stg.preppa.test/wlcm/webhook", "someone-elses-secret");
        var old = Wlcm.AddWebhook(oldUrl, TestSettings.WlcmWebhookSecret);
        await StoreAsync(new WlcmWebhookSetting(old.Id, oldUrl, Hash(TestSettings.WlcmWebhookSecret)));

        await Bootstrapper.EnsureAsync(Ct);

        AssertReplaced(old, foreign);
    }

    [Fact]
    public async Task Ensure_DeletedAtWlcm_RegistersAgain()
    {
        await Bootstrapper.EnsureAsync(Ct);
        Wlcm.ClearWebhooks();

        await Bootstrapper.EnsureAsync(Ct);

        var webhook = Assert.Single(Wlcm.Webhooks);
        Assert.Equal(Url, webhook.Url);
        Assert.Equal(webhook.Id, (await StoredAsync(fixture.Services))!.Id);
    }

    [Fact]
    public async Task Ensure_CreateAnswerLost_NextStartTakesItOver()
    {
        var foreign = Wlcm.AddWebhook("https://stg.preppa.test/wlcm/webhook", "someone-elses-secret");
        Wlcm.DropNext(FakeWlcmApi.WebhooksPath, HttpMethod.Post);

        await Bootstrapper.EnsureAsync(Ct);
        var lost = Assert.Single(Wlcm.Webhooks, webhook => webhook.Url == Url);
        await Bootstrapper.EnsureAsync(Ct);

        Assert.Equal([foreign, lost], Wlcm.Webhooks);
        Assert.Equal(new WlcmWebhookSetting(lost.Id, Url, Hash(TestSettings.WlcmWebhookSecret)), await StoredAsync(fixture.Services));
    }

    [Fact]
    public async Task Ensure_OurUrlAtWlcm_NothingStored_TakesItOver()
    {
        // Made by a release that stored nothing before the call.
        var lost = Wlcm.AddWebhook(Url, TestSettings.WlcmWebhookSecret);

        await Bootstrapper.EnsureAsync(Ct);

        Assert.Equal([lost], Wlcm.Webhooks);
        Assert.Equal(lost.Id, (await StoredAsync(fixture.Services))!.Id);
    }

    [Fact]
    public async Task Ensure_SecondOneAtOurUrl_RemovesOnlyThat()
    {
        var foreign = Wlcm.AddWebhook("https://stg.preppa.test/wlcm/webhook", "someone-elses-secret");
        var second = Wlcm.AddWebhook(Url, TestSettings.WlcmWebhookSecret);
        var known = Wlcm.AddWebhook(Url, TestSettings.WlcmWebhookSecret);
        await StoreAsync(new WlcmWebhookSetting(known.Id, Url, Hash(TestSettings.WlcmWebhookSecret)));

        await Bootstrapper.EnsureAsync(Ct);

        Assert.Equal([foreign, known], Wlcm.Webhooks);
        Assert.Single(Wlcm.Requests, request => request is { Method: "DELETE" } && request.Path == $"{FakeWlcmApi.WebhooksPath}/{second.Id}");
        Assert.Equal(known.Id, (await StoredAsync(fixture.Services))!.Id);
    }

    [Theory]
    [InlineData(Url, "the-old-secret")]
    [InlineData("https://old-tunnel.trycloudflare.com/wlcm/webhook", TestSettings.WlcmWebhookSecret)]
    public async Task Ensure_CreateAnswerLost_ThenSecretOrUrlChanged_ReplacesIt(string oldUrl, string oldSecret)
    {
        // The start that lost the answer stored what it asked for, without an id.
        var foreign = Wlcm.AddWebhook("https://stg.preppa.test/wlcm/webhook", "someone-elses-secret");
        var lost = Wlcm.AddWebhook(oldUrl, oldSecret);
        await StoreAsync(new WlcmWebhookSetting(0, oldUrl, Hash(oldSecret)));

        await Bootstrapper.EnsureAsync(Ct);

        AssertReplaced(lost, foreign);
    }

    [Fact]
    public async Task Ensure_StoredIdKnown_AnotherOneAtItsOldUrl_IsNotOurs()
    {
        // Settings copied from another environment name its URL: with an id stored, only that id is ours there.
        const string othersUrl = "https://prod.preppa.test/wlcm/webhook";
        var others = Wlcm.AddWebhook(othersUrl, "someone-elses-secret");
        await StoreAsync(new WlcmWebhookSetting(others.Id + 1_000, othersUrl, Hash(TestSettings.WlcmWebhookSecret)));

        await Bootstrapper.EnsureAsync(Ct);

        Assert.Contains(others, Wlcm.Webhooks);
        Assert.Equal(Url, Assert.Single(Wlcm.Webhooks, webhook => webhook != others).Url);
    }

    [Fact]
    public async Task Ensure_WlcmFails_DoesNotThrow()
    {
        Wlcm.FailNext(FakeWlcmApi.WebhooksPath, HttpStatusCode.InternalServerError);

        await Bootstrapper.EnsureAsync(Ct);

        Assert.Empty(Wlcm.Webhooks);
        Assert.Null(await StoredAsync(fixture.Services));
    }

    [Fact]
    public async Task Start_RegisterWebhookOn_Registers()
    {
        await using var factory = new ApiFactory(
            fixture.ConnectionString,
            new Dictionary<string, string?> { ["Wlcm:RegisterWebhook"] = "true" });

        await factory.Services.GetRequiredService<WlcmWebhookBootstrapper>().ExecuteTask!.WaitAsync(Ct);

        var webhook = Assert.Single(factory.Wlcm.Webhooks);
        Assert.Equal(Url, webhook.Url);
        Assert.Equal(webhook.Id, (await StoredAsync(factory.Services))!.Id);
    }

    [Fact]
    public async Task Start_WithoutRunServer_DoesNotRegister()
    {
        await using var factory = new ApiFactory(
            fixture.ConnectionString,
            new Dictionary<string, string?> { ["Wlcm:RegisterWebhook"] = "true", ["Jobs:RunServer"] = "false" });

        await factory.Services.GetRequiredService<WlcmWebhookBootstrapper>().ExecuteTask!.WaitAsync(Ct);

        Assert.Empty(factory.Wlcm.Webhooks);
        Assert.Null(await StoredAsync(factory.Services));
    }

    private void AssertReplaced(FakeWlcmApi.FakeWebhook old, FakeWlcmApi.FakeWebhook foreign)
    {
        Assert.Equal(2, Wlcm.Webhooks.Count);
        Assert.Contains(foreign, Wlcm.Webhooks);
        Assert.DoesNotContain(Wlcm.Webhooks, webhook => webhook.Id == old.Id);
        var created = Assert.Single(Wlcm.Webhooks, webhook => webhook.Url == Url);
        Assert.Equal(TestSettings.WlcmWebhookSecret, created.SecretKey);
        Assert.Single(Wlcm.Requests, request => request is { Method: "DELETE" } && request.Path == $"{FakeWlcmApi.WebhooksPath}/{old.Id}");
    }

    private Task StoreAsync(WlcmWebhookSetting setting) =>
        WriteSettingAsync(fixture.Services, JsonSerializer.Serialize(setting));

    private static async Task<WlcmWebhookSetting?> StoredAsync(IServiceProvider services) =>
        await ReadSettingAsync(services) is { } value ? JsonSerializer.Deserialize<WlcmWebhookSetting>(value) : null;

    private static string Hash(string secret) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    private static async Task<string?> ReadSettingAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        return await db.Settings.AsNoTracking()
            .Where(setting => setting.Key == WlcmWebhookBootstrapper.SettingKey)
            .Select(setting => setting.Value)
            .SingleOrDefaultAsync(Ct);
    }

    private static async Task WriteSettingAsync(IServiceProvider services, string? value)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        await db.Settings.Where(setting => setting.Key == WlcmWebhookBootstrapper.SettingKey).ExecuteDeleteAsync(Ct);
        if (value is not null)
        {
            db.Settings.Add(new Setting { Key = WlcmWebhookBootstrapper.SettingKey, Value = value, CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync(Ct);
        }
    }
}
