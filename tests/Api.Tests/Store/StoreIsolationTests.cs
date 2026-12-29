using System.Net;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Tests.Isolation;

namespace Preppa.Api.Tests.Store;

/// <summary>
/// Criterion 6: on one cook's site nothing of another cook's. Every <c>/api/store</c> route has a probe below: a visitor of
/// cook A's site asks for cook B's rows. A new route fails here until it has one.
/// </summary>
public sealed class StoreIsolationTests(ApiPostgresFixture fixture)
{
    private const string Sentinel = "sentinel-cook-b";

    /// <summary>The routes that write; B's menu in a cart is <see cref="StoreCartTests.ACartThatCannotBe_IsRefused"/>.</summary>
    private static readonly string[] Writes = ["POST /api/store/carts", "POST /api/store/events"];

    /// <summary>The path after <c>/api/store</c>, and whether it names a row of B (then 404).</summary>
    private static readonly Dictionary<string, (Func<CookIsolationTests.Victim, string> Path, bool NamesARow)> Probes = new()
    {
        ["GET /api/store/"] = (_ => "", false),
        ["GET /api/store/menus/{id:long}"] = (victim => $"/menus/{victim.World.MenuId}", true),
        ["GET /api/store/dishes"] = (_ => "/dishes", false),
    };

    [Fact]
    public void EveryStoreRoute_HasAProbe()
    {
        var mapped = fixture.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText?.StartsWith("/api/store", StringComparison.Ordinal) == true)
            .SelectMany(endpoint => endpoint.Metadata.GetRequiredMetadata<HttpMethodMetadata>().HttpMethods.Select(method => $"{method} {endpoint.RoutePattern.RawText}"));

        Assert.Equal(Probes.Keys.Concat(Writes).Order(StringComparer.Ordinal), mapped.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task AnotherCooksRows_AreNotOnTheSite()
    {
        var victim = await CookIsolationTests.SeedVictimAsync(fixture);
        var victimSlug = await StoreApi.OpenAsync(fixture.Services, victim.World.Cook.CookId);
        var cook = await Customers.CustomerApi.SeedWorldAsync(fixture.Services);
        var slug = await StoreApi.OpenAsync(fixture.Services, cook.Cook.CookId);
        using var visitor = fixture.CreateClient();

        foreach (var (route, (path, namesARow)) in Probes)
        {
            var own = await StoreApi.GetAsync(visitor, victimSlug, path(victim));
            var other = await StoreApi.GetAsync(visitor, slug, path(victim));

            Assert.True(own.Status == HttpStatusCode.OK, $"{route} on its own site: {own.Status}");
            Assert.True(other.Status == (namesARow ? HttpStatusCode.NotFound : HttpStatusCode.OK), $"{route}: {other.Status} {other.Body}");
            Assert.DoesNotContain(Sentinel, other.Body, StringComparison.Ordinal);
        }
    }

    /// <summary>A signed-in cook's token on another cook's site opens nothing more: the host alone decides.</summary>
    [Fact]
    public async Task ATokenChangesNothing()
    {
        var victim = await CookIsolationTests.SeedVictimAsync(fixture);
        var world = await Customers.CustomerApi.SeedWorldAsync(fixture.Services);
        var slug = await StoreApi.OpenAsync(fixture.Services, world.Cook.CookId);
        using var cookB = fixture.CreateClient(Customers.CustomerApi.CookToken(fixture.Services, victim.World.Cook));

        Assert.Equal(HttpStatusCode.NotFound, (await StoreApi.GetAsync(cookB, slug, $"/menus/{victim.World.MenuId}")).Status);
        Assert.Equal(HttpStatusCode.OK, (await StoreApi.GetAsync(cookB, slug, $"/menus/{world.MenuId}")).Status);
    }
}
