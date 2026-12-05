using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Domain;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using static Oshpazim.Api.Tests.Owner.StatsSeed;

namespace Oshpazim.Api.Tests.Owner;

/// <summary>
/// SPEC acceptance Q5 and plan decision 9: support and the owner never see a personal address. Every
/// <c>GET /api/admin/*</c> route the API maps is called (with the cook's id where it takes one); no answer carries the
/// personal address's name, text or point, and no <c>events</c> row does either.
/// </summary>
public sealed class AdminPersonalAddressPrivacyTests(ApiPostgresFixture fixture)
{
    private const string Sentinel = "sentinel-admin-personal";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task EveryAdminGet_HidesPersonalAddresses()
    {
        var services = fixture.Services;
        var cook = await CookAsync(services, $"Privacy {Guid.NewGuid():N}"[..20], CookStatus.Active);
        await MenuAsync(services, cook.CookId, TashkentTime.Today(DateTimeOffset.UtcNow), MenuStatus.Open,
            new SeedOrder("IT Park", 30_000), new SeedOrder(Sentinel, 30_000, Personal: true));
        await RefreshAsync(services);

        var routes = services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText?.StartsWith("/api/admin", StringComparison.Ordinal) == true
                && endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains("GET") == true)
            .Select(endpoint => endpoint.RoutePattern.RawText!)
            .ToList();
        Assert.NotEmpty(routes);

        using var client = fixture.CreateClient(await AdminTokenAsync(services, AdminRole.Owner));
        foreach (var route in routes)
        {
            var path = route.Replace("{id:long}", cook.CookId.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
            using var response = await client.GetAsync(path, Ct);
            var body = await response.Content.ReadAsStringAsync(Ct);
            Assert.True((int)response.StatusCode < 500, $"{path}: {(int)response.StatusCode}");
            Assert.False(body.Contains(Sentinel, StringComparison.Ordinal), $"{path} shows a personal address: {body}");
            Assert.False(body.Contains("41.2875", StringComparison.Ordinal) || body.Contains("69.2041", StringComparison.Ordinal), $"{path} shows a point: {body}");
        }

        await using var scope = services.CreateAsyncScope();
        var payloads = await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().Events.IgnoreQueryFilters()
            .Where(row => row.CookId == cook.CookId).Select(row => row.Payload).ToListAsync(Ct);
        Assert.DoesNotContain(payloads, payload => payload != null && payload.Contains(Sentinel, StringComparison.Ordinal) || payload != null && payload.Contains("41.2875", StringComparison.Ordinal));
    }
}
