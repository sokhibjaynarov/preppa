using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Tests.Customers;
using Oshpazim.Infrastructure.Persistence;
using static Oshpazim.Api.Tests.Deadlines.DeadlineWorld;

namespace Oshpazim.Api.Tests.Courier;

/// <summary>
/// Step 13: a courier link reaches only its own cook, menu and addresses. Every <c>/api/courier</c> route the API
/// maps is found over its routes and must be listed here with a probe. The attacker holds a link to IT Park; the
/// victims are the same menu's other stop (Bank, on another courier's link) and another cook's whole menu. A probe
/// that names a victim's order or address must get 404 and change nothing; every other answer must name none of the
/// victims' orders or addresses, and nothing of theirs may change.
/// </summary>
public sealed class CourierIsolationTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    private enum Expect
    {
        NotFound,
        NoVictimData,
    }

    private sealed record Victims(long[] OrderIds, long[] AddressIds);

    private sealed record Probe(Expect Expect, Func<HttpClient, Victims, Task<HttpResponseMessage>[]> Send);

    private static readonly Dictionary<string, Probe> Probes = new()
    {
        ["GET /api/courier/page"] = new(Expect.NoVictimData, (client, _) => [client.GetAsync("/api/courier/page", Ct)]),
        ["POST /api/courier/depart"] = new(Expect.NoVictimData, (client, _) => [client.PostAsJsonAsync("/api/courier/depart", new { }, Ct)]),
        ["POST /api/courier/deliver"] = new(Expect.NotFound, (client, victims) =>
        [
            .. victims.OrderIds.Select(id => client.PostAsJsonAsync("/api/courier/deliver", new { orderIds = new[] { id } }, Ct)),
            .. victims.AddressIds.Select(id => client.PostAsJsonAsync("/api/courier/deliver", new { addressId = id }, Ct)),
        ]),
        ["POST /api/courier/cash"] = new(Expect.NotFound, (client, victims) =>
        [
            .. victims.OrderIds.Select(id => client.PostAsJsonAsync("/api/courier/cash", new { orderId = id, amount = 1_000, clientRequestId = Guid.NewGuid() }, Ct)),
        ]),
    };

    [Fact]
    public void EveryCourierEndpoint_HasAnIsolationProbe()
    {
        var mapped = Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText?.StartsWith("/api/courier", StringComparison.Ordinal) == true)
            .SelectMany(endpoint => (endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["ANY"])
                .Select(method => $"{method} {endpoint.RoutePattern.RawText}"))
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(Probes.Keys.Order(StringComparer.Ordinal), mapped);
    }

    [Fact]
    public async Task EveryCourierEndpoint_StaysInsideItsLink()
    {
        var world = await CourierWorld.CreateAsync(fixture);
        var other = await CourierWorld.CreateAsync(fixture);
        var (_, token) = await world.LinkAsync(Services, world.ItParkId);
        await world.LinkAsync(Services, world.BankId, world.BoburHomeId);
        await other.LinkAsync(Services, other.ItParkId);
        var victims = new Victims(
            [world.KamolaOrder, world.BoburOrder, other.DilnozaOrder, other.SardorOrder, other.KamolaOrder, other.BoburOrder],
            [world.BankId, world.BoburHomeId, other.ItParkId, other.BankId, other.BoburHomeId]);
        var before = await SnapshotAsync(victims);
        using var client = CourierWorld.Client(fixture, token);

        foreach (var (route, probe) in Probes)
        {
            foreach (var sending in probe.Send(client, victims))
            {
                using var response = await sending;
                var body = await response.Content.ReadAsStringAsync(Ct);
                if (probe.Expect == Expect.NotFound)
                {
                    Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"{route}: {(int)response.StatusCode} {body}");
                    Assert.Equal("not_found", await CustomerApi.CodeAsync(response));
                }
                else
                {
                    Assert.True(response.IsSuccessStatusCode, $"{route}: {(int)response.StatusCode} {body}");
                    var page = JsonNode.Parse(body)!;
                    var stops = page["stops"]!.AsArray();
                    Assert.DoesNotContain(stops, stop => victims.AddressIds.Contains(stop!["addressId"]!.GetValue<long>()));
                    Assert.DoesNotContain(
                        stops.SelectMany(stop => stop!["orders"]!.AsArray()),
                        order => victims.OrderIds.Contains(order!["id"]!.GetValue<long>()));
                }

                Assert.Equal(before, await SnapshotAsync(victims));
            }
        }
    }

    private async Task<string> SnapshotAsync(Victims victims)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        var orders = await db.Orders.IgnoreQueryFilters().AsNoTracking().Where(order => victims.OrderIds.Contains(order.Id))
            .OrderBy(order => order.Id).Select(order => $"{order.Id}:{order.Status}:{order.PaidStatus}:{order.DeliveredAt}").ToListAsync(Ct);
        var payments = await db.Payments.IgnoreQueryFilters().AsNoTracking()
            .CountAsync(payment => payment.OrderId != null && victims.OrderIds.Contains(payment.OrderId.Value), Ct);
        var started = await db.CourierLinks.IgnoreQueryFilters().AsNoTracking()
            .CountAsync(link => link.StartedAt != null && victims.AddressIds.Any(id => link.AddressIds!.Contains(id)), Ct);
        return $"{string.Join(',', orders)}|{payments}|{started}";
    }
}
