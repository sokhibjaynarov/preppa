using System.Net;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Auth;

namespace Preppa.Api.Tests.Http;

/// <summary>
/// Every endpoint that works without a token, with its limit per visitor address or the reason it has none. A new anonymous
/// endpoint fails here until it is added on purpose. (The Hangfire dashboard is not mapped in this host: its gate is the
/// owner's cookie, HangfireDashboardTests.)
/// </summary>
public sealed class AnonymousEndpointTests(ApiPostgresFixture fixture)
{
    private static readonly Dictionary<string, AddressLimit> Limited = new(StringComparer.Ordinal)
    {
        ["POST /api/auth/miniapp"] = AddressLimit.MiniAppSignIn,
        ["POST /api/auth/admin"] = AddressLimit.AdminSignIn,
        ["POST /api/auth/impersonation/exchange"] = AddressLimit.ImpersonationExchange,
        ["GET /api/courier/page"] = AddressLimit.Courier,
        ["POST /api/courier/depart"] = AddressLimit.Courier,
        ["POST /api/courier/deliver"] = AddressLimit.Courier,
        ["POST /api/courier/cash"] = AddressLimit.Courier,
        ["GET /pay/{reference}/{provider}"] = AddressLimit.InvoicePay,
        ["GET /api/maps/config"] = AddressLimit.MapsConfig,
        ["GET /api/store/"] = AddressLimit.Store,
        ["GET /api/store/menus/{id:long}"] = AddressLimit.Store,
        ["GET /api/store/dishes"] = AddressLimit.Store,
        ["POST /api/store/carts"] = AddressLimit.StoreCarts,
        ["POST /api/store/events"] = AddressLimit.StoreEvents,
        ["GET /store-page/{**path}"] = AddressLimit.Store,
        ["HEAD /store-page/{**path}"] = AddressLimit.Store,
        ["POST /api/client-errors"] = AddressLimit.ClientErrors,
        ["POST /api/client-errors/csp"] = AddressLimit.CspReports,
    };

    private static readonly Dictionary<string, string> NeverLimited = new(StringComparer.Ordinal)
    {
        ["POST /tg/{botId:long}"] = "Telegram's webhook: few addresses, bursts; every request carries the bot's secret",
        ["POST /wlcm/webhook"] = "WLCM's webhook: signed; a refused one would be a payment nobody sees",
        ["* /health"] = "health checks of the container and of Caddy",
        ["* /health/ready"] = "health checks of the deploy and of the outside monitor",
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void EveryAnonymousEndpoint_IsLimitedByAddress_OrListedAsNeverLimited()
    {
        var anonymous = Routes()
            .Where(route => route.Endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            .ToDictionary(route => route.Name, route => route.Endpoint.Metadata.GetMetadata<AddressLimit>(), StringComparer.Ordinal);

        Assert.Equal(Limited.Keys.Concat(NeverLimited.Keys).Order(StringComparer.Ordinal), anonymous.Keys.Order(StringComparer.Ordinal));
        Assert.All(Limited, expected => Assert.Same(expected.Value, anonymous[expected.Key]));
        Assert.All(NeverLimited.Keys, name => Assert.Null(anonymous[name]));
    }

    /// <summary>No limit of any kind on a webhook: neither per address nor a policy of its own.</summary>
    [Theory]
    [InlineData("POST /tg/{botId:long}", "/tg/424242")]
    [InlineData("POST /wlcm/webhook", "/wlcm/webhook")]
    public async Task Webhooks_AreNeverLimited(string name, string path)
    {
        Assert.Null(Routes().Single(route => route.Name == name).Endpoint.Metadata.GetMetadata<EnableRateLimitingAttribute>());

        await using var factory = new ApiFactory(
            fixture.ConnectionString,
            typeof(AddressLimitOptions).GetProperties().Where(property => property.CanWrite)
                .ToDictionary(property => $"{AddressLimitOptions.SectionName}:{property.Name}", string? (_) => "1"));
        using var client = factory.CreateClient();
        for (var i = 0; i < 100; i++)
        {
            using var content = new StringContent("{}", Encoding.UTF8, "application/json");
            using var response = await client.PostAsync(path, content, Ct);
            Assert.True(response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.NotFound or HttpStatusCode.BadRequest, $"{path} {i}: {(int)response.StatusCode}");
        }
    }

    private List<(string Name, RouteEndpoint Endpoint)> Routes() =>
        [.. fixture.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .SelectMany(endpoint => (endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["*"])
                .Select(method => ($"{method} {endpoint.RoutePattern.RawText}", endpoint)))];
}
