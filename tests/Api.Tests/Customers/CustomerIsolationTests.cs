using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Customers;
using Oshpazim.Api.Tests.Seed;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Orders;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Tests.Customers;

/// <summary>
/// Change 2: one customer can never reach another customer's data, in the same cook or another one. Every
/// <c>/api/customer</c> endpoint the API maps is found by reflection over its routes and must be listed below with a
/// probe: an endpoint that takes a resource id gets the victim's id and must answer 404; every other endpoint must
/// answer without any of the victim's data. A new endpoint without a probe fails
/// <see cref="EveryCustomerEndpoint_HasAnIsolationProbe"/>.
/// </summary>
public sealed partial class CustomerIsolationTests(ApiPostgresFixture fixture)
{
    private const string VictimName = "SentinelVictimBobur";
    private const string VictimComment = "sentinel-victim-comment";
    private const long VictimLedger = -7_777_777;

    private static CancellationToken Ct => CustomerApi.Ct;

    private IServiceProvider Services => fixture.Services;

    private enum Expect
    {
        /// <summary>The victim's resource id: 404, and nothing changes.</summary>
        NotFound,

        /// <summary>No resource id: any answer, but none of the victim's data in it.</summary>
        NoVictimData,
    }

    private sealed record Victim(SeededCustomer Customer, long OrderId, Guid ClientRequestId, long MenuId);

    private sealed record Probe(Expect Expect, Func<HttpClient, Victim, CustomerWorld, Task<HttpResponseMessage>> Send);

    /// <summary>Every customer endpoint, as "METHOD route template", with its probe.</summary>
    private static readonly Dictionary<string, Probe> Probes = new()
    {
        ["GET /api/customer/me"] = new(Expect.NoVictimData, (client, _, _) => client.GetAsync("/api/customer/me", Ct)),
        ["POST /api/customer/phone"] = new(Expect.NoVictimData, (client, _, _) => client.PostAsync("/api/customer/phone", null, Ct)),
        ["POST /api/customer/profile"] = new(Expect.NoVictimData, (client, _, _) => client.PostAsJsonAsync("/api/customer/profile", new { }, Ct)),
        ["PATCH /api/customer/profile"] = new(Expect.NoVictimData, (client, _, _) => client.PatchAsJsonAsync("/api/customer/profile", new { remindersEnabled = true }, Ct)),
        ["GET /api/customer/offices"] = new(Expect.NoVictimData, (client, _, world) => client.GetAsync($"/api/customer/offices?group={world.GroupRef}", Ct)),
        ["POST /api/customer/write-access"] = new(Expect.NoVictimData, (client, _, _) => client.PostAsJsonAsync("/api/customer/write-access", new { }, Ct)),
        ["POST /api/customer/office-request"] = new(Expect.NoVictimData, (client, _, _) => client.PostAsJsonAsync("/api/customer/office-request", new { }, Ct)),
        ["GET /api/customer/menus/today"] = new(Expect.NoVictimData, (client, _, _) => client.GetAsync("/api/customer/menus/today", Ct)),
        ["GET /api/customer/menus/{id:long}"] = new(Expect.NoVictimData, (client, victim, _) => client.GetAsync($"/api/customer/menus/{victim.MenuId}", Ct)),

        // Placing an order with the victim's client_request_id must not hand back the victim's order.
        ["POST /api/customer/menus/{id:long}/orders"] = new(Expect.NoVictimData, (client, victim, world) => CustomerApi.PlaceAsync(
            client, victim.MenuId, CustomerApi.OrderBody(victim.ClientRequestId, lines: [(world.SaladItemId, 1)]))),
        ["GET /api/customer/orders"] = new(Expect.NoVictimData, (client, _, _) => client.GetAsync("/api/customer/orders", Ct)),
        ["GET /api/customer/orders/{id:long}"] = new(Expect.NotFound, (client, victim, _) => client.GetAsync($"/api/customer/orders/{victim.OrderId}", Ct)),
        ["PUT /api/customer/orders/{id:long}"] = new(Expect.NotFound, (client, victim, world) => client.PutAsJsonAsync(
            $"/api/customer/orders/{victim.OrderId}",
            new { items = new[] { new { menuItemId = world.PlovItemId, qty = 1 } }, paymentMethod = "cash" },
            Ct)),
        ["POST /api/customer/orders/{id:long}/cancel"] = new(Expect.NotFound, (client, victim, _) => client.PostAsJsonAsync(
            $"/api/customer/orders/{victim.OrderId}/cancel", new { }, Ct)),
        ["GET /api/customer/balance"] = new(Expect.NoVictimData, (client, _, _) => client.GetAsync("/api/customer/balance", Ct)),
    };

    [Fact]
    public void EveryCustomerEndpoint_HasAnIsolationProbe()
    {
        var mapped = Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText?.StartsWith("/api/customer", StringComparison.Ordinal) == true)
            .SelectMany(endpoint => (endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["ANY"])
                .Select(method => $"{method} {endpoint.RoutePattern.RawText}"))
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(Probes.Keys.Order(StringComparer.Ordinal), mapped);
    }

    [Fact]
    public async Task AnotherCustomerOfTheSameCook_IsInvisibleOnEveryEndpoint()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: 10);
        var victim = await VictimAsync(world);
        await AssertIsolatedAsync(world, victim);
    }

    [Fact]
    public async Task ACustomerOfAnotherCook_IsInvisibleOnEveryEndpoint()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: 10);
        var otherCook = await CustomerApi.SeedWorldAsync(Services, plovLimit: 10);
        var victim = await VictimAsync(otherCook);
        await AssertIsolatedAsync(world, victim);
    }

    private async Task AssertIsolatedAsync(CustomerWorld world, Victim victim)
    {
        var attacker = await CustomerApi.CustomerAsync(Services, world, firstName: "Attacker");
        using var client = fixture.CreateClient(attacker.Token);
        var before = await SnapshotAsync(victim);

        foreach (var (route, probe) in Probes)
        {
            using var response = await probe.Send(client, victim, world);
            var body = await response.Content.ReadAsStringAsync(Ct);
            if (probe.Expect == Expect.NotFound)
            {
                Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"{route}: expected 404, got {(int)response.StatusCode} {body}");
            }

            Assert.True((int)response.StatusCode < 500, $"{route}: {(int)response.StatusCode} {body}");
            Assert.False(body.Contains(VictimName, StringComparison.Ordinal), $"{route} leaked the victim's name: {body}");
            Assert.False(body.Contains(VictimComment, StringComparison.Ordinal), $"{route} leaked the victim's order comment: {body}");
            Assert.False(body.Contains("7777777", StringComparison.Ordinal), $"{route} leaked the victim's balance: {body}");
            Assert.False(
                OrderIdField().Matches(body).Any(match => match.Groups["id"].Value == victim.OrderId.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                $"{route} named the victim's order: {body}");
        }

        Assert.Equal(before, await SnapshotAsync(victim));
    }

    /// <summary>A customer with a live order (comment, client_request_id) on their cook's menu and a ledger debt.</summary>
    private async Task<Victim> VictimAsync(CustomerWorld victimWorld)
    {
        var customer = await CustomerApi.CustomerAsync(Services, victimWorld, firstName: VictimName);
        var requestId = Guid.NewGuid();
        using var client = fixture.CreateClient(customer.Token);
        using var placed = await CustomerApi.PlaceAsync(
            client, victimWorld.MenuId, CustomerApi.OrderBody(requestId, comment: VictimComment, lines: [(victimWorld.PlovItemId, 2)]));
        var orderId = (await CustomerApi.ReadAsync<CustomerPlacedOrderResponse>(Services, placed)).Order.Id;

        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        db.LedgerEntries.Add(new LedgerEntry
        {
            CookId = victimWorld.Cook.CookId, CookCustomerId = customer.ProfileId!.Value, Type = LedgerEntryType.Adjustment, Amount = VictimLedger,
        });
        await db.SaveChangesAsync(Ct);
        return new Victim(customer, orderId, requestId, victimWorld.MenuId);
    }

    private async Task<string> SnapshotAsync(Victim victim)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        var order = await db.Orders.IgnoreQueryFilters().AsNoTracking().SingleAsync(row => row.Id == victim.OrderId, Ct);
        var items = await db.OrderItems.IgnoreQueryFilters().AsNoTracking().Where(item => item.OrderId == victim.OrderId)
            .Select(item => $"{item.MenuItemId}x{item.Qty}").ToListAsync(Ct);
        var profile = await db.CookCustomers.IgnoreQueryFilters().AsNoTracking().SingleAsync(row => row.Id == victim.Customer.ProfileId, Ct);
        return $"{order.Status}|{order.Total}|{order.Comment}|{order.PaymentMethod}|{string.Join(',', items)}|{profile.OfficeId}|{profile.RemindersEnabled}|{profile.CanMessage}";
    }

    /// <summary>
    /// Fields that name an order by id outside an order object (whose comment sentinel already gives a leak away); a
    /// bare "id" is not checked: menus, offices and profiles have their own sequences and may share a number.
    /// </summary>
    [GeneratedRegex(@"""(?:myOrderId|existingOrderId)""\s*:\s*(?<id>\d+)")]
    private static partial Regex OrderIdField();
}
