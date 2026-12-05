using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Auth;
using Oshpazim.Api.Tests.Isolation;
using Oshpazim.Api.Tests.Seed;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Tests.Impersonation;

/// <summary>
/// Step 14 acceptance: a read-only "Oshpaz nomidan kirish" session gets 403 <c>impersonation_read_only</c> on every
/// writing <c>/api/cook</c> route. Routes come from the API's own route table, so a new writing route (step 13's courier
/// too) is covered as soon as it is mapped; its request is its <see cref="CookIsolationTests"/> probe, aimed at the
/// impersonated cook's own rows, so only the impersonation gate stands between the request and a change.
/// </summary>
public sealed class ImpersonationReadOnlyTests(ApiPostgresFixture fixture)
{
    private static readonly string[] ReadMethods = ["GET", "HEAD"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task EveryWritingCookRoute_IsRefused()
    {
        var victim = await CookIsolationTests.SeedVictimAsync(fixture);
        var cookId = victim.World.Cook.CookId;
        var api = ImpersonationApi.For(fixture);
        var support = await api.AdminAsync(AdminRole.Support);
        var session = await api.SessionAsync(support, cookId);
        using var client = api.Client(session.Token);
        var snapshot = await CookIsolationTests.SnapshotAsync(fixture.Services, victim);
        var rows = await RowCountsAsync(cookId, support.UserId);

        var writes = WritingCookRoutes();
        Assert.Contains("POST /api/cook/dishes/", writes);
        Assert.Contains("PUT /api/cook/settings", writes);
        foreach (var route in writes)
        {
            Assert.True(CookIsolationTests.Probes.TryGetValue(route, out var probe), $"No request for {route}: add its probe to CookIsolationTests.");
            using var response = await probe.Send(client, victim);
            var body = await response.Content.ReadAsStringAsync(Ct);
            var expected = TenantEndpointExtensions.ImpersonationForbidden.Contains(route) ? "impersonation_not_allowed" : "impersonation_read_only";
            Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{route}: {(int)response.StatusCode} {body}");
            Assert.Equal(expected, JsonNode.Parse(body)?["code"]?.GetValue<string>());
        }

        Assert.Equal(snapshot, await CookIsolationTests.SnapshotAsync(fixture.Services, victim));
        Assert.Equal(rows, await RowCountsAsync(cookId, support.UserId));
        Assert.Empty(await api.AuditAsync(cookId, "impersonation.write"));
    }

    [Fact]
    public async Task ReadOnlySession_ReadsTheCookPanel()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var api = ImpersonationApi.For(fixture);
        var support = await api.AdminAsync(AdminRole.Support);
        var session = await api.SessionAsync(support, cook.CookId);

        foreach (var path in new[] { "/api/cook/today", "/api/cook/start", "/api/cook/settings", "/api/cook/dishes", "/api/cook/customers", "/api/cook/menus" })
        {
            var reply = await api.GetAsync(session.Token, path);
            Assert.True(reply.Status == HttpStatusCode.OK, $"{path}: {(int)reply.Status} {reply.Body}");
        }
    }

    /// <summary>Every <c>/api/cook</c> route that is not a read, as "METHOD route template".</summary>
    private List<string> WritingCookRoutes() =>
        fixture.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText?.StartsWith("/api/cook", StringComparison.Ordinal) == true)
            .SelectMany(endpoint => (endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["POST"])
                .Select(method => (Method: method, Route: endpoint.RoutePattern.RawText!)))
            .Where(endpoint => !ReadMethods.Contains(endpoint.Method))
            .Select(endpoint => $"{endpoint.Method} {endpoint.Route}")
            .Order(StringComparer.Ordinal)
            .ToList();

    /// <summary>Row counts of the cook's tables a write could add to, plus the admin's location requests.</summary>
    private async Task<string> RowCountsAsync(long cookId, long adminUserId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        var counts = new[]
        {
            await db.Dishes.IgnoreQueryFilters().CountAsync(row => row.CookId == cookId, Ct),
            await db.DailyMenus.IgnoreQueryFilters().CountAsync(row => row.CookId == cookId, Ct),
            await db.DailyMenuItems.IgnoreQueryFilters().CountAsync(row => row.CookId == cookId, Ct),
            await db.Addresses.IgnoreQueryFilters().CountAsync(row => row.CookId == cookId, Ct),
            await db.CookCustomers.IgnoreQueryFilters().CountAsync(row => row.CookId == cookId, Ct),
            await db.Orders.IgnoreQueryFilters().CountAsync(row => row.CookId == cookId, Ct),
            await db.Payments.IgnoreQueryFilters().CountAsync(row => row.CookId == cookId, Ct),
            await db.LedgerEntries.IgnoreQueryFilters().CountAsync(row => row.CookId == cookId, Ct),
            await db.BonusRules.IgnoreQueryFilters().CountAsync(row => row.CookId == cookId, Ct),
            await db.MenuPosts.IgnoreQueryFilters().CountAsync(row => row.CookId == cookId, Ct),
            await db.DebtNotices.IgnoreQueryFilters().CountAsync(row => row.CookId == cookId, Ct),
            await db.GroupLinkTokens.IgnoreQueryFilters().CountAsync(row => row.CookId == cookId, Ct),
            await db.Events.IgnoreQueryFilters().CountAsync(row => row.CookId == cookId, Ct),
            await db.LocationRequests.CountAsync(row => row.UserId == adminUserId, Ct),
        };
        var cook = await db.Cooks.IgnoreQueryFilters().AsNoTracking().SingleAsync(row => row.Id == cookId, Ct);
        return string.Join(',', counts) + $"|{cook.DisplayName}|{cook.PhotoKey}|{string.Join('-', cook.WorkDays)}|{cook.DefaultDeliveryFee}"
            + $"|{cook.NotifyEachOrder}|{cook.DebtRemindersEnabled}|{cook.CreditAllowed}|{cook.LastActiveAt}";
    }
}
