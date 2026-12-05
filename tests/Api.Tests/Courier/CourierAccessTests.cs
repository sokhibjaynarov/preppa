using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Tests.Customers;
using Oshpazim.Infrastructure.Courier;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using static Oshpazim.Api.Tests.Deadlines.DeadlineWorld;

namespace Oshpazim.Api.Tests.Courier;

/// <summary>
/// Step 13 decision 4 and 17: the token travels in <c>X-Courier-Token</c>; no token, a wrong one, an expired or a
/// revoked one and any other role's JWT all get the same 404 <c>courier_link_unavailable</c> on every courier route;
/// a courier token opens nothing else. The token is never written to logs or <c>audit_log</c>; answers are not cached
/// and send no referrer.
/// </summary>
public sealed class CourierAccessTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    private static readonly (HttpMethod Method, string Path, object? Body)[] Routes =
    [
        (HttpMethod.Get, "/api/courier/page", null),
        (HttpMethod.Post, "/api/courier/depart", new { }),
        (HttpMethod.Post, "/api/courier/deliver", new { orderIds = new[] { 1 } }),
        (HttpMethod.Post, "/api/courier/cash", new { orderId = 1, amount = 1000, clientRequestId = Guid.NewGuid() }),
    ];

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, (HttpMethod Method, string Path, object? Body) route)
    {
        var request = new HttpRequestMessage(route.Method, route.Path);
        if (route.Body is not null)
        {
            request.Content = JsonContent.Create(route.Body);
        }

        return client.SendAsync(request, Ct);
    }

    private static async Task AssertUnavailableAsync(HttpResponseMessage response, string because)
    {
        Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"{because}: {(int)response.StatusCode}");
        Assert.Equal("courier_link_unavailable", await CustomerApi.CodeAsync(response));
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Equal("no-referrer", Assert.Single(response.Headers.GetValues("Referrer-Policy")));
    }

    [Fact]
    public async Task NoWrongExpiredRevokedOrForeignToken_IsTheSame404_OnEveryRoute()
    {
        var world = await CourierWorld.CreateAsync(fixture);
        var (expiredId, expired) = await world.LinkAsync(Services, world.ItParkId);
        var (revokedId, revoked) = await world.LinkAsync(Services, world.BankId);
        await using (var scope = Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
            await db.CourierLinks.IgnoreQueryFilters().Where(link => link.Id == expiredId)
                .ExecuteUpdateAsync(set => set.SetProperty(link => link.ExpiresAt, DateTimeOffset.UtcNow.AddSeconds(-1)), Ct);
            scope.ServiceProvider.GetRequiredService<CookTenant>().SetCook(world.CookId);
            await scope.ServiceProvider.GetRequiredService<CourierLinks>().RevokeAsync(revokedId, world.World.Cook.OwnerUserId, Ct);
        }

        var cookJwt = CustomerApi.CookToken(Services, world.World.Cook);
        var clients = new (string Name, HttpClient Client)[]
        {
            ("no token", CourierWorld.Client(fixture, null)),
            ("garbage", CourierWorld.Client(fixture, "not-a-token")),
            ("unknown", CourierWorld.Client(fixture, CourierLinkRulesToken())),
            ("expired", CourierWorld.Client(fixture, expired)),
            ("revoked", CourierWorld.Client(fixture, revoked)),
            ("cook jwt", fixture.CreateClient(cookJwt)),
            ("customer jwt", fixture.CreateClient(world.Dilnoza.Token)),
            ("cook jwt in the courier header", CourierWorld.Client(fixture, cookJwt)),
        };
        try
        {
            foreach (var (name, client) in clients)
            {
                foreach (var route in Routes)
                {
                    using var response = await SendAsync(client, route);
                    await AssertUnavailableAsync(response, $"{name} {route.Method} {route.Path}");
                }
            }
        }
        finally
        {
            foreach (var (_, client) in clients)
            {
                client.Dispose();
            }
        }

        // Nothing moved: the expired link's orders are still being prepared.
        var statuses = await CourierWorld.WithDbAsync(Services, world.CookId, db => db.Orders.Where(order => order.MenuId == world.World.MenuId)
            .Select(order => order.Status).Distinct().ToListAsync(Ct));
        Assert.Equal([Domain.Orders.OrderStatus.Preparing], statuses);
    }

    private static string CourierLinkRulesToken() => Domain.Delivery.CourierLinkRules.NewToken();

    [Fact]
    public async Task CourierToken_OpensNoOtherApi()
    {
        var world = await CourierWorld.CreateAsync(fixture);
        var (_, token) = await world.LinkAsync(Services, world.ItParkId);
        using var header = CourierWorld.Client(fixture, token);
        using var bearer = fixture.CreateClient(token);

        foreach (var path in new[] { "/api/cook/today", "/api/customer/me", "/api/admin/cooks", "/api/me" })
        {
            foreach (var client in new[] { header, bearer })
            {
                using var response = await client.GetAsync(path, Ct);
                Assert.True(response.StatusCode == HttpStatusCode.Unauthorized, $"{path}: {(int)response.StatusCode}");
            }
        }
    }

    [Fact]
    public async Task ActiveLink_AnswersAreNotCached_AndSendNoReferrer()
    {
        var world = await CourierWorld.CreateAsync(fixture);
        var (_, token) = await world.LinkAsync(Services, world.ItParkId);
        using var client = CourierWorld.Client(fixture, token);

        using var page = await client.GetAsync("/api/courier/page", Ct);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Equal("no-store", page.Headers.CacheControl?.ToString());
        Assert.Equal("no-referrer", Assert.Single(page.Headers.GetValues("Referrer-Policy")));
    }

    [Fact]
    public async Task Token_IsNeverLogged_NorInTheAuditLog()
    {
        var world = await CourierWorld.CreateAsync(fixture);
        var (linkId, token) = await world.LinkAsync(Services, world.ItParkId);
        using var client = CourierWorld.Client(fixture, token);

        (await client.GetAsync("/api/courier/page", Ct)).Dispose();
        (await client.PostAsJsonAsync("/api/courier/depart", new { }, Ct)).Dispose();
        (await client.PostAsJsonAsync("/api/courier/deliver", new { orderIds = new[] { world.DilnozaOrder } }, Ct)).Dispose();
        (await client.PostAsJsonAsync("/api/courier/cash", new { orderId = world.DilnozaOrder, amount = 1_000, clientRequestId = Guid.NewGuid() }, Ct)).Dispose();
        (await client.PostAsJsonAsync("/api/courier/cash", new { orderId = 0, amount = -5, clientRequestId = Guid.Empty }, Ct)).Dispose();
        (await client.PostAsync("/api/courier/deliver", new StringContent("{not json", new MediaTypeHeaderValue("application/json")), Ct)).Dispose();
        using (var revoke = Services.CreateAsyncScope())
        {
            revoke.ServiceProvider.GetRequiredService<CookTenant>().SetCook(world.CookId);
            await revoke.ServiceProvider.GetRequiredService<CourierLinks>().RevokeAsync(linkId, world.World.Cook.OwnerUserId, Ct);
        }

        (await client.GetAsync("/api/courier/page", Ct)).Dispose();

        Assert.DoesNotContain(fixture.Logs.Entries, entry => entry.Contains(token, StringComparison.Ordinal));
        var audit = await CourierWorld.WithDbAsync(Services, world.CookId, db => db.AuditLog.IgnoreQueryFilters()
            .Where(row => row.CookId == world.CookId).Select(row => new { row.Before, row.After, row.EntityId }).ToListAsync(Ct));
        Assert.NotEmpty(audit);
        Assert.DoesNotContain(audit, row => $"{row.Before}{row.After}{row.EntityId}".Contains(token, StringComparison.Ordinal));
    }
}
