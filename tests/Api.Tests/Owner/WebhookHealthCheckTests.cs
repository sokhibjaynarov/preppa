using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Owner;
using Oshpazim.Domain.Platform;
using Oshpazim.Tests.Shared;
using static Oshpazim.Api.Tests.Owner.StatsSeed;

namespace Oshpazim.Api.Tests.Owner;

/// <summary>Step 14, Task 6: every WebhookHealthCheck run stores one <c>webhook_checks</c> row per bot.</summary>
public sealed class WebhookHealthCheckTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    private WebhookHealthCheckJob Job => Services.GetRequiredService<WebhookHealthCheckJob>();

    private Task<WebhookCheck> RowAsync(long botId) =>
        WithDbAsync(Services, db => db.WebhookChecks.AsNoTracking().SingleAsync(row => row.BotId == botId, Ct));

    private static FakeTelegramResponse Info(string url, int pending, long? errorAt = null, string? error = null)
    {
        var info = new JsonObject { ["url"] = url, ["has_custom_certificate"] = false, ["pending_update_count"] = pending };
        if (errorAt is { } at)
        {
            info["last_error_date"] = at;
            info["last_error_message"] = error;
        }

        return FakeTelegramResponse.Ok(info);
    }

    [Fact]
    public async Task HealthCheck_StoresResultPerBot_SecondRunUpdates()
    {
        var cook = await CookAsync(Services);
        var errorAt = DateTimeOffset.UtcNow.AddHours(-2).ToUnixTimeSeconds();
        var url = $"{ApiFactory.WebhookBaseUrl}/tg/{cook.BotId}";
        fixture.Factory.Telegram.On(cook.BotId, "getWebhookInfo", _ => Info(url, 3, errorAt, "Connection timed out"));

        await Job.RunOnceAsync([cook.BotId], [], Ct);

        var first = await RowAsync(cook.BotId);
        Assert.Equal(cook.CookId, first.CookId);
        Assert.Equal(3, first.PendingUpdateCount);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(errorAt), first.LastErrorAt);
        Assert.Equal("Connection timed out", first.LastErrorMessage);
        Assert.True(first.UrlMatches);
        Assert.Null(first.CheckError);

        fixture.Factory.Telegram.On(cook.BotId, "getWebhookInfo", _ => Info("https://elsewhere.test/tg/1", 0));
        await Job.RunOnceAsync([cook.BotId], [], Ct);

        var second = await RowAsync(cook.BotId);
        Assert.Equal(0, second.PendingUpdateCount);
        Assert.Null(second.LastErrorAt);
        Assert.Null(second.LastErrorMessage);
        Assert.False(second.UrlMatches);
        Assert.True(second.CheckedAt > first.CheckedAt);
        Assert.Equal(1, await WithDbAsync(Services, db => db.WebhookChecks.CountAsync(row => row.BotId == cook.BotId, Ct)));
    }

    [Fact]
    public async Task HealthCheck_FailedCall_StoresCheckError()
    {
        var cook = await CookAsync(Services);
        fixture.Factory.Telegram.On(cook.BotId, "getWebhookInfo", _ => FakeTelegramResponse.Error(400, "Bad Request: nope"));

        await Job.RunOnceAsync([cook.BotId], [], Ct);

        var row = await RowAsync(cook.BotId);
        Assert.Contains("400", row.CheckError, StringComparison.Ordinal);
        Assert.Equal(0, row.PendingUpdateCount);
        Assert.Null(row.LastErrorAt);
        Assert.False(row.UrlMatches);
    }

    // A store failure (here: the pending_update_count check constraint) must not stop the run for the other bots.
    [Fact]
    public async Task HealthCheck_StoreFailureOfOneBot_DoesNotStopTheOthers()
    {
        var broken = await CookAsync(Services);
        var healthy = await CookAsync(Services);
        fixture.Factory.Telegram.On(broken.BotId, "getWebhookInfo", _ => Info("https://x.test", -1));
        fixture.Factory.Telegram.On(healthy.BotId, "getWebhookInfo", _ => Info($"{ApiFactory.WebhookBaseUrl}/tg/{healthy.BotId}", 2));

        await Job.RunOnceAsync([broken.BotId, healthy.BotId], [], Ct);

        Assert.Equal(2, (await RowAsync(healthy.BotId)).PendingUpdateCount);
        Assert.Equal(0, await WithDbAsync(Services, db => db.WebhookChecks.CountAsync(row => row.BotId == broken.BotId, Ct)));
    }
}