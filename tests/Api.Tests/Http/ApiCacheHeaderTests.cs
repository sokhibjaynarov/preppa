using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Domain.Users;
using static Preppa.Api.Tests.Owner.StatsSeed;

namespace Preppa.Api.Tests.Http;

/// <summary>
/// No answer under <c>/api</c> may be kept by a browser or a proxy: <c>Cache-Control: no-store</c>, errors and downloads too,
/// unless the endpoint asks for caching itself.
/// </summary>
public sealed partial class ApiCacheHeaderTests(ApiPostgresFixture fixture)
{
    /// <summary>Cached on purpose, and why. An endpoint that sets its own header must be added here.</summary>
    private static readonly Dictionary<string, string> CachedOnPurpose = new(StringComparer.Ordinal)
    {
        // Anonymous and the same for everybody: the address of the map style (MapsConfigTests).
        ["GET /api/maps/config"] = "public, max-age=300",
    };

    [Fact]
    public async Task EveryApiRoute_AnswersNoStore_UnlessItIsCachedOnPurpose()
    {
        var routes = fixture.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText?.StartsWith("/api/", StringComparison.Ordinal) == true)
            .SelectMany(endpoint => (endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [])
                .Select(method => (Method: method, Route: endpoint.RoutePattern.RawText!)))
            .Distinct()
            .ToList();
        Assert.True(routes.Count > 100, $"{routes.Count} routes");
        Assert.All(CachedOnPurpose.Keys, route => Assert.Contains(route, routes.Select(mapped => $"{mapped.Method} {mapped.Route}")));

        using var client = fixture.CreateClient();
        foreach (var (method, route) in routes)
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), RouteValue().Replace(route, "1"));
            using var response = await client.SendAsync(request, Ct);

            var expected = CachedOnPurpose.GetValueOrDefault($"{method} {route}", "no-store");
            Assert.True(expected == response.Headers.CacheControl?.ToString(), $"{method} {route}: {(int)response.StatusCode} {response.Headers.CacheControl}");
        }
    }

    [Fact]
    public async Task AnswersWithData_AreNoStore()
    {
        using var owner = fixture.CreateClient(await AdminTokenAsync(fixture.Services, AdminRole.Owner));

        using var json = await owner.GetAsync("/api/me", Ct);
        using var csv = await owner.GetAsync("/api/admin/cooks.csv?q=nobody-at-all", Ct);
        using var empty = await owner.PostAsync("/api/admin/hangfire-session", null, Ct);

        Assert.Equal((HttpStatusCode.OK, "application/json"), (json.StatusCode, json.Content.Headers.ContentType?.MediaType));
        Assert.Equal((HttpStatusCode.OK, "text/csv"), (csv.StatusCode, csv.Content.Headers.ContentType?.MediaType));
        Assert.Equal(HttpStatusCode.NoContent, empty.StatusCode);
        Assert.All([json, csv, empty], response => Assert.Equal("no-store", response.Headers.CacheControl?.ToString()));
    }

    /// <summary>Routing ignores case, so the header must too; an address nobody mapped is an answer as well.</summary>
    [Theory]
    [InlineData("GET", "/API/me", HttpStatusCode.OK)]
    [InlineData("GET", "/api/no-such-thing", HttpStatusCode.NotFound)]
    [InlineData("DELETE", "/api/me", HttpStatusCode.MethodNotAllowed)]
    [InlineData("POST", "/api/auth/admin", HttpStatusCode.UnsupportedMediaType)]
    public async Task AnyPathUnderApi_IsNoStore(string method, string path, HttpStatusCode expected)
    {
        using var owner = fixture.CreateClient(await AdminTokenAsync(fixture.Services, AdminRole.Owner));
        using var request = new HttpRequestMessage(new HttpMethod(method), path) { Content = new StringContent("x", MediaTypeHeaderValue.Parse("text/plain")) };

        using var response = await owner.SendAsync(request, Ct);

        Assert.Equal(expected, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task ValidationProblem_IsNoStore()
    {
        using var owner = fixture.CreateClient(await AdminTokenAsync(fixture.Services, AdminRole.Owner));

        using var response = await owner.PutAsJsonAsync("/api/admin/settings", new { trialDays = -5 }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }

    [GeneratedRegex(@"\{[^}]+\}")]
    private static partial Regex RouteValue();
}
