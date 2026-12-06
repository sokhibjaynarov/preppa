using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Auth;
using Oshpazim.Api.Billing;
using Oshpazim.Api.Owner;
using Oshpazim.Api.Tests.Billing;
using Oshpazim.Api.Tests.Seed;
using Oshpazim.Api.Tests.Telegram;
using Oshpazim.Domain.Platform;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using static Oshpazim.Api.Tests.Owner.StatsSeed;

namespace Oshpazim.Api.Tests.Owner;

/// <summary>
/// Step 14, Task 12: <c>GET/PUT /api/admin/settings</c> (owner only): the trial length for new cooks, the invoice term,
/// the nightly report time and the work days a new cook starts with. The keys are global, so the class runs in the
/// billing collection and puts every key back as it found it.
/// </summary>
[Collection(BillingCollection.Name)]
public sealed class PlatformSettingsTests(ApiPostgresFixture fixture) : IAsyncLifetime
{
    private static readonly string[] Keys = ["trial_days", "invoice_due_days", "nightly_report_time", "default_work_days"];

    private Dictionary<string, string> _saved = [];

    private IServiceProvider Services => fixture.Services;

    public async ValueTask InitializeAsync() =>
        _saved = await WithDbAsync(Services, async db =>
            await db.Settings.AsNoTracking().Where(setting => Keys.Contains(setting.Key)).ToDictionaryAsync(setting => setting.Key, setting => setting.Value, Ct));

    public async ValueTask DisposeAsync() =>
        await WithDbAsync(Services, async db =>
        {
            await db.Settings.Where(setting => Keys.Contains(setting.Key)).ExecuteDeleteAsync(CancellationToken.None);
            foreach (var (key, value) in _saved)
            {
                await BillingSettings.SetAsync(db, key, value, CancellationToken.None);
            }
        });

    private async Task<HttpClient> OwnerAsync() => fixture.CreateClient(await AdminTokenAsync(Services, AdminRole.Owner));

    private static async Task ClearAsync(IServiceProvider services) =>
        await WithDbAsync(services, async db => await db.Settings.Where(setting => Keys.Contains(setting.Key)).ExecuteDeleteAsync(Ct));

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    private static async Task<JsonObject> ReadAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonObject>(Ct))!;

    [Fact]
    public async Task Get_WithNothingSet_ReturnsTheDefaults()
    {
        await ClearAsync(Services);
        using var owner = await OwnerAsync();

        var settings = await ReadAsync(await owner.GetAsync("/api/admin/settings", Ct));

        Assert.Equal(14, settings["trialDays"]!.GetValue<int>());
        Assert.Equal(7, settings["invoiceDueDays"]!.GetValue<int>());
        Assert.Equal("21:00", settings["nightlyReportTime"]!.GetValue<string>());
        Assert.Equal([1, 2, 3, 4, 5], settings["defaultWorkDays"]!.AsArray().Select(day => day!.GetValue<int>()));
    }

    [Fact]
    public async Task Settings_RoundTrip_AndAudit()
    {
        await ClearAsync(Services);
        using var owner = await OwnerAsync();

        using var put = await owner.PutAsJsonAsync(
            "/api/admin/settings", new { trialDays = 21, invoiceDueDays = 10, nightlyReportTime = "20:30", defaultWorkDays = new[] { 5, 1, 3 } }, Ct);

        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var expected = """{"trialDays":21,"invoiceDueDays":10,"nightlyReportTime":"20:30","defaultWorkDays":[1,3,5]}""";
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), await ReadAsync(put)));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), await ReadAsync(await owner.GetAsync("/api/admin/settings", Ct))));

        await WithDbAsync(Services, async db =>
        {
            Assert.Equal(10, await BillingSettings.DueDaysAsync(db, Ct));
            var audit = await db.AuditLog.IgnoreQueryFilters([TenantFilter.Name])
                .Where(entry => entry.Action == "settings.update").OrderByDescending(entry => entry.Id).FirstAsync(Ct);
            Assert.Equal(AuditActorType.Owner, audit.ActorType);
            Assert.Equal("settings", audit.Entity);
            var before = JsonNode.Parse(audit.Before!)!;
            var after = JsonNode.Parse(audit.After!)!;
            Assert.Equal(14, before["trialDays"]!.GetValue<int>());
            Assert.Equal(21, after["trialDays"]!.GetValue<int>());
            Assert.Equal("20:30", after["nightlyReportTime"]!.GetValue<string>());
        });
    }

    [Theory]
    [InlineData("""{"trialDays":0,"invoiceDueDays":7,"nightlyReportTime":"21:00","defaultWorkDays":[1]}""", "trialDays")]
    [InlineData("""{"trialDays":91,"invoiceDueDays":7,"nightlyReportTime":"21:00","defaultWorkDays":[1]}""", "trialDays")]
    [InlineData("""{"invoiceDueDays":7,"nightlyReportTime":"21:00","defaultWorkDays":[1]}""", "trialDays")]
    [InlineData("""{"trialDays":14,"invoiceDueDays":0,"nightlyReportTime":"21:00","defaultWorkDays":[1]}""", "invoiceDueDays")]
    [InlineData("""{"trialDays":14,"invoiceDueDays":61,"nightlyReportTime":"21:00","defaultWorkDays":[1]}""", "invoiceDueDays")]
    [InlineData("""{"trialDays":14,"invoiceDueDays":7,"nightlyReportTime":"24:00","defaultWorkDays":[1]}""", "nightlyReportTime")]
    [InlineData("""{"trialDays":14,"invoiceDueDays":7,"nightlyReportTime":"9:5","defaultWorkDays":[1]}""", "nightlyReportTime")]
    [InlineData("""{"trialDays":14,"invoiceDueDays":7,"nightlyReportTime":"soon","defaultWorkDays":[1]}""", "nightlyReportTime")]
    [InlineData("""{"trialDays":14,"invoiceDueDays":7,"nightlyReportTime":"21:00","defaultWorkDays":[]}""", "defaultWorkDays")]
    [InlineData("""{"trialDays":14,"invoiceDueDays":7,"nightlyReportTime":"21:00","defaultWorkDays":[0]}""", "defaultWorkDays")]
    [InlineData("""{"trialDays":14,"invoiceDueDays":7,"nightlyReportTime":"21:00","defaultWorkDays":[8]}""", "defaultWorkDays")]
    [InlineData("""{"trialDays":14,"invoiceDueDays":7,"nightlyReportTime":"21:00","defaultWorkDays":[2,2]}""", "defaultWorkDays")]
    public async Task TrialDays_Out_Of_Range_400(string json, string field)
    {
        await ClearAsync(Services);
        using var owner = await OwnerAsync();

        using var response = await owner.PutAsync("/api/admin/settings", Json(json), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains($"\"{field}\"", await response.Content.ReadAsStringAsync(Ct));
        await WithDbAsync(Services, async db => Assert.Empty(await db.Settings.Where(setting => Keys.Contains(setting.Key)).ToListAsync(Ct)));
    }

    [Fact]
    public async Task NewCook_GetsDefaultWorkDays_And_TrialDays()
    {
        await ClearAsync(Services);
        using var owner = await OwnerAsync();
        (await owner.PutAsJsonAsync(
            "/api/admin/settings", new { trialDays = 30, invoiceDueDays = 7, nightlyReportTime = "21:00", defaultWorkDays = new[] { 2, 4 } }, Ct)).EnsureSuccessStatusCode();

        var before = DateTimeOffset.UtcNow;
        var registered = await PlatformBotTests.RegisterCookAsync(fixture.Factory, TelegramUpdates.User(ApiSeed.NextTelegramId(), "Sozlama"));

        await WithDbAsync(Services, async db =>
        {
            var cook = await db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).SingleAsync(row => row.Id == registered.CookId, Ct);
            Assert.Equal(new[] { 2, 4 }, cook.WorkDays);
            Assert.InRange(cook.TrialEndsAt!.Value, before.AddDays(30).AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(30).AddMinutes(1));
        });
    }

    [Fact]
    public async Task NewCook_WithNoWorkDaysSetting_KeepsMondayToFriday()
    {
        await ClearAsync(Services);

        var registered = await PlatformBotTests.RegisterCookAsync(fixture.Factory, TelegramUpdates.User(ApiSeed.NextTelegramId(), "Sozlamasiz"));

        await WithDbAsync(Services, async db =>
            Assert.Equal(new[] { 1, 2, 3, 4, 5 }, (await db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).SingleAsync(row => row.Id == registered.CookId, Ct)).WorkDays));
    }

    [Fact]
    public async Task NightlyReport_UsesNewTime()
    {
        await ClearAsync(Services);
        using var owner = await OwnerAsync();
        (await owner.PutAsJsonAsync(
            "/api/admin/settings", new { trialDays = 14, invoiceDueDays = 7, nightlyReportTime = "06:05", defaultWorkDays = new[] { 1 } }, Ct)).EnsureSuccessStatusCode();

        await WithDbAsync(Services, async db => Assert.Equal(new TimeOnly(6, 5), await NightlyOwnerReportJob.ReportTimeAsync(db, Ct)));
    }

    [Fact]
    public async Task EverySettingsRoute_IsOwnerOnly_SupportGets403()
    {
        var routes = fixture.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText is { } raw
                && (raw.StartsWith("/api/admin/settings", StringComparison.Ordinal)
                    || raw.StartsWith("/api/admin/admins", StringComparison.Ordinal)
                    || raw.StartsWith("/api/admin/templates", StringComparison.Ordinal)))
            .SelectMany(endpoint => (endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? []).Select(method => (
                Method: method,
                Route: endpoint.RoutePattern.RawText!,
                Policies: endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(data => data.Policy ?? "").ToList())))
            .ToList();

        // settings GET/PUT, admins GET/PUT/remove, templates GET/PUT/reset.
        Assert.Equal(8, routes.Count);
        Assert.All(routes, route => Assert.True(route.Policies.Contains(Policies.Owner), $"{route.Method} {route.Route} is not owner only"));

        using var support = fixture.CreateClient(await AdminTokenAsync(Services, AdminRole.Support));
        foreach (var route in routes)
        {
            var path = route.Route.Replace("{id:long}", "1", StringComparison.Ordinal);
            using var request = new HttpRequestMessage(new HttpMethod(route.Method), path) { Content = Json("{}") };
            using var response = await support.SendAsync(request, Ct);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
    }
}
