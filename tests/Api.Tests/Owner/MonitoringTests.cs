using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Oshpazim.Api.Deadlines;
using Oshpazim.Domain.Platform;
using Oshpazim.Domain.Users;
using static Oshpazim.Api.Tests.Owner.StatsSeed;

namespace Oshpazim.Api.Tests.Owner;

/// <summary>Step 14, Task 8: the bot error list and the "Texnik monitoring" page's data.</summary>
[Collection(HangfireGlobalState.Name)]
public sealed class MonitoringTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    private static async Task AddErrorAsync(IServiceProvider services, long? cookId, long botId, int code, string method, DateTimeOffset at) =>
        await WithDbAsync(services, async db =>
        {
            db.BotErrors.Add(new BotError { CookId = cookId, BotId = botId, ChatId = 7, Method = method, ErrorCode = code, Description = "d " + code, CreatedAt = at });
            await db.SaveChangesAsync(Ct);
        });

    [Theory]
    [InlineData("to=9999-12-31")]
    [InlineData("from=0001-01-01")]
    [InlineData("from=9999-12-31&to=9999-12-31")]
    public async Task BotErrors_ExtremeDate_400(string query)
    {
        using var client = fixture.CreateClient(await AdminTokenAsync(Services, AdminRole.Support));

        using var response = await client.GetAsync($"/api/admin/bot-errors?{query}", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task BotErrors_HugePage_EmptyNot500()
    {
        using var client = fixture.CreateClient(await AdminTokenAsync(Services, AdminRole.Support));

        using var response = await client.GetAsync($"/api/admin/bot-errors?page={int.MaxValue}", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty((await response.Content.ReadFromJsonAsync<JsonObject>(Ct))!["items"]!.AsArray());
    }

    [Fact]
    public async Task BotErrors_FilterAndPage()
    {
        var cook = await CookAsync(Services, "Xatoli oshpaz");
        var other = await CookAsync(Services, "Boshqa oshpaz");
        var now = DateTimeOffset.UtcNow;
        for (var i = 0; i < 52; i++)
        {
            await AddErrorAsync(Services, cook.CookId, cook.BotId, i == 0 ? 429 : 403, "sendMessage", now.AddMinutes(-i - 1));
        }

        await AddErrorAsync(Services, other.CookId, other.BotId, 400, "editMessageText", now);
        var old = Today.AddDays(-40);
        await AddErrorAsync(Services, cook.CookId, cook.BotId, 500, "getMe", new DateTimeOffset(old.ToDateTime(new TimeOnly(12, 0)), TimeSpan.FromHours(5)).ToUniversalTime());

        using var client = fixture.CreateClient(await AdminTokenAsync(Services, AdminRole.Support));

        var page1 = (await client.GetFromJsonAsync<JsonObject>($"/api/admin/bot-errors?cookId={cook.CookId}", Ct))!;
        Assert.Equal(53, page1["total"]!.GetValue<int>());
        var items1 = page1["items"]!.AsArray();
        Assert.Equal(50, items1.Count);
        Assert.Equal("Xatoli oshpaz", items1[0]!["cookName"]!.GetValue<string>());
        Assert.Equal(429, items1[0]!["errorCode"]!.GetValue<int>());
        Assert.Equal(cook.BotId, items1[0]!["botId"]!.GetValue<long>());

        var page2 = (await client.GetFromJsonAsync<JsonObject>($"/api/admin/bot-errors?cookId={cook.CookId}&page=2", Ct))!;
        Assert.Equal(3, page2["items"]!.AsArray().Count);
        Assert.Equal("getMe", page2["items"]![2]!["method"]!.GetValue<string>());

        var byCode = (await client.GetFromJsonAsync<JsonObject>($"/api/admin/bot-errors?cookId={cook.CookId}&errorCode=429", Ct))!;
        Assert.Equal(1, byCode["total"]!.GetValue<int>());

        var byBot = (await client.GetFromJsonAsync<JsonObject>($"/api/admin/bot-errors?botId={other.BotId}", Ct))!;
        Assert.Equal(1, byBot["total"]!.GetValue<int>());

        var byDate = (await client.GetFromJsonAsync<JsonObject>(
            $"/api/admin/bot-errors?cookId={cook.CookId}&from={old:yyyy-MM-dd}&to={old:yyyy-MM-dd}", Ct))!;
        Assert.Equal(1, byDate["total"]!.GetValue<int>());
        Assert.Equal("getMe", byDate["items"]![0]!["method"]!.GetValue<string>());

        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/admin/bot-errors?from=nope", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/admin/bot-errors?page=0", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/admin/bot-errors?from=2026-02-02&to=2026-01-01", Ct)).StatusCode);
    }

    [Fact]
    public async Task BotErrors_RequireAdmin()
    {
        using var anonymous = fixture.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/admin/bot-errors", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/admin/monitoring", Ct)).StatusCode);
    }

    [Fact]
    public async Task Monitoring_WebhooksFromChecks()
    {
        var cook = await CookAsync(Services, "Webhookli oshpaz");
        var platformBotId = 9_000_000_000L + cook.CookId;
        var checkedAt = DateTimeOffset.UtcNow.AddMinutes(-3);
        await WithDbAsync(Services, async db =>
        {
            db.WebhookChecks.AddRange(
                new WebhookCheck { BotId = cook.BotId, CookId = cook.CookId, CheckedAt = checkedAt, PendingUpdateCount = 4, UrlMatches = false, LastErrorMessage = "timeout", LastErrorAt = checkedAt.AddMinutes(-1) },
                new WebhookCheck { BotId = platformBotId, CookId = null, CheckedAt = checkedAt, PendingUpdateCount = 0, UrlMatches = true });
            await db.SaveChangesAsync(Ct);
        });

        using var client = fixture.CreateClient(await AdminTokenAsync(Services, AdminRole.Support));
        var body = (await client.GetFromJsonAsync<JsonObject>("/api/admin/monitoring", Ct))!;
        var hooks = body["webhooks"]!.AsArray();

        var cookRow = hooks.Single(row => row!["botId"]!.GetValue<long>() == cook.BotId)!;
        Assert.Equal("Webhookli oshpaz", cookRow["cookName"]!.GetValue<string>());
        Assert.Equal(cook.CookId, cookRow["cookId"]!.GetValue<long>());
        Assert.Equal(4, cookRow["pendingUpdateCount"]!.GetValue<int>());
        Assert.False(cookRow["urlMatches"]!.GetValue<bool>());
        Assert.False(string.IsNullOrEmpty(cookRow["botUsername"]?.GetValue<string>()));

        var platformRow = hooks.Single(row => row!["botId"]!.GetValue<long>() == platformBotId)!;
        Assert.Null(platformRow["cookName"]);
        Assert.Null(platformRow["cookId"]);
    }

    [Fact]
    public async Task Monitoring_JobsUnavailableWithoutHangfire()
    {
        using var client = fixture.CreateClient(await AdminTokenAsync(Services, AdminRole.Support));
        var body = (await client.GetFromJsonAsync<JsonObject>("/api/admin/monitoring", Ct))!;

        Assert.False(body["jobs"]!["available"]!.GetValue<bool>());
        Assert.Empty(body["jobs"]!["items"]!.AsArray());
    }

    [Fact]
    public async Task Monitoring_ReadsRecurringJobs()
    {
        await using var factory = new ApiFactory(
            fixture.ConnectionString,
            new Dictionary<string, string?> { ["Jobs:Enabled"] = "true", ["Jobs:RunServer"] = "false" });
        var services = factory.Services;
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
            "Bearer", await AdminTokenAsync(services, AdminRole.Support));

        var body = (await client.GetFromJsonAsync<JsonObject>("/api/admin/monitoring", Ct))!;

        Assert.True(body["jobs"]!["available"]!.GetValue<bool>());
        var job = body["jobs"]!["items"]!.AsArray().Single(item => item!["id"]!.GetValue<string>() == CloseDeadlinesJob.Id)!;
        Assert.Equal("* * * * *", job["cron"]!.GetValue<string>());
        Assert.NotNull(job["nextRunAt"]);
        Assert.Null(job["lastRunAt"]);
        Assert.Null(job["lastError"]);
    }
}
