using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Customers;
using Preppa.Api.Tests.Seed;
using Preppa.Domain.Finance;
using Preppa.Domain.Orders;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Api.Tests.Customers;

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
    private const string VictimAddress = "sentinel-victim-address";
    private const double VictimLat = 37.777777;

    private static CancellationToken Ct => CustomerApi.Ct;

    private IServiceProvider Services => fixture.Services;

    private enum Expect
    {
        /// <summary>The victim's resource id: 404, and nothing changes.</summary>
        NotFound,

        /// <summary>No resource id: any answer, but none of the victim's data in it.</summary>
        NoVictimData,
    }

    private sealed record Victim(SeededCustomer Customer, long OrderId, Guid ClientRequestId, long MenuId, long AddressId, Guid AddressRequestId, long ReceiptId);

    private sealed record Probe(Expect Expect, Func<HttpClient, Victim, CustomerWorld, Task<HttpResponseMessage>> Send);

    /// <summary>Every customer endpoint, as "METHOD route template", with its probe.</summary>
    private static readonly Dictionary<string, Probe> Probes = new()
    {
        ["GET /api/customer/me"] = new(Expect.NoVictimData, (client, _, _) => client.GetAsync("/api/customer/me", Ct)),
        ["POST /api/customer/phone"] = new(Expect.NoVictimData, (client, _, _) => client.PostAsync("/api/customer/phone", null, Ct)),
        ["POST /api/customer/profile"] = new(Expect.NoVictimData, (client, _, _) => client.PostAsJsonAsync("/api/customer/profile", new { }, Ct)),
        ["PATCH /api/customer/profile"] = new(Expect.NoVictimData, (client, victim, _) => client.PatchAsJsonAsync("/api/customer/profile", new { remindersEnabled = true, addressId = victim.AddressId }, Ct)),
        ["GET /api/customer/addresses"] = new(Expect.NoVictimData, (client, _, world) => client.GetAsync($"/api/customer/addresses?group={world.GroupRef}", Ct)),

        // Creating an address with the victim's client_request_id must not hand back the victim's address.
        ["POST /api/customer/addresses"] = new(Expect.NoVictimData, (client, victim, _) => client.PostAsJsonAsync(
            "/api/customer/addresses", CustomerApi.AddressBody("Mening uyim", victim.AddressRequestId), Ct)),
        ["PUT /api/customer/addresses/{id:long}"] = new(Expect.NotFound, (client, victim, _) => client.PutAsJsonAsync(
            $"/api/customer/addresses/{victim.AddressId}", CustomerApi.AddressBody("Hijacked"), Ct)),
        ["POST /api/customer/addresses/{id:long}/deactivate"] = new(Expect.NotFound, (client, victim, _) => client.PostAsJsonAsync(
            $"/api/customer/addresses/{victim.AddressId}/deactivate", new { }, Ct)),
        // The victim's received bot location (the map fallback) is theirs alone.
        ["POST /api/customer/location-request"] = new(Expect.NoVictimData, (client, _, _) => client.PostAsJsonAsync("/api/customer/location-request", new { }, Ct)),
        ["GET /api/customer/location-request"] = new(Expect.NoVictimData, (client, _, _) => client.GetAsync("/api/customer/location-request", Ct)),
        ["POST /api/customer/write-access"] = new(Expect.NoVictimData, (client, _, _) => client.PostAsJsonAsync("/api/customer/write-access", new { }, Ct)),
        ["GET /api/customer/menus/today"] = new(Expect.NoVictimData, (client, _, _) => client.GetAsync("/api/customer/menus/today", Ct)),
        ["GET /api/customer/menus/{id:long}"] = new(Expect.NoVictimData, (client, victim, _) => client.GetAsync($"/api/customer/menus/{victim.MenuId}", Ct)),
        ["GET /api/customer/menus/available"] = new(Expect.NoVictimData, (client, _, _) => client.GetAsync("/api/customer/menus/available", Ct)),
        // A cart has nobody's name on it: whoever has its link reads the dishes in it.
        ["GET /api/customer/web-carts/{token}"] = new(Expect.NoVictimData, (client, _, _) => client.GetAsync("/api/customer/web-carts/made-up", Ct)),
        ["GET /api/customer/dishes"] = new(Expect.NoVictimData, (client, _, _) => client.GetAsync("/api/customer/dishes", Ct)),

        // Placing an order with the victim's client_request_id must not hand back the victim's order.
        ["POST /api/customer/menus/{id:long}/orders"] = new(Expect.NoVictimData, async (client, victim, world) =>
        {
            // To the victim's personal address: as if it did not exist; then with the victim's request id.
            using var toVictimsAddress = await CustomerApi.PlaceAsync(
                client, victim.MenuId, CustomerApi.OrderBodyTo(victim.AddressId, null, lines: [(world.SaladItemId, 1)]));
            Assert.Equal(HttpStatusCode.NotFound, toVictimsAddress.StatusCode);
            return await CustomerApi.PlaceAsync(client, victim.MenuId, CustomerApi.OrderBody(victim.ClientRequestId, lines: [(world.SaladItemId, 1)]));
        }),
        ["GET /api/customer/orders"] = new(Expect.NoVictimData, (client, _, _) => client.GetAsync("/api/customer/orders", Ct)),
        ["GET /api/customer/orders/{id:long}"] = new(Expect.NotFound, (client, victim, _) => client.GetAsync($"/api/customer/orders/{victim.OrderId}", Ct)),
        ["PUT /api/customer/orders/{id:long}"] = new(Expect.NotFound, (client, victim, world) => client.PutAsJsonAsync(
            $"/api/customer/orders/{victim.OrderId}",
            new { items = new[] { new { menuItemId = world.PlovItemId, qty = 1 } }, paymentMethod = "cash" },
            Ct)),
        ["POST /api/customer/orders/{id:long}/cancel"] = new(Expect.NotFound, (client, victim, _) => client.PostAsJsonAsync(
            $"/api/customer/orders/{victim.OrderId}/cancel", new { }, Ct)),
        ["POST /api/customer/orders/{id:long}/receipts"] = new(Expect.NotFound, (client, victim, _) => Receipts.ReceiptWorld.UploadWith(
            client, victim.OrderId, Receipts.ReceiptWorld.Jpeg(200, 200), Guid.NewGuid())),
        ["GET /api/customer/orders/{id:long}/receipts/{receiptId:long}/image"] = new(Expect.NotFound, (client, victim, _) => client.GetAsync(
            $"/api/customer/orders/{victim.OrderId}/receipts/{victim.ReceiptId}/image", Ct)),
        ["GET /api/customer/balance"] = new(Expect.NoVictimData, (client, _, _) => client.GetAsync("/api/customer/balance", Ct)),
        ["GET /api/customer/forget"] = new(Expect.NoVictimData, (client, _, _) => client.GetAsync("/api/customer/forget", Ct)),

        // Last: it could end the attacker's own session.
        ["POST /api/customer/forget"] = new(Expect.NoVictimData, (client, _, _) => client.PostAsJsonAsync("/api/customer/forget", new { }, Ct)),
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
            Assert.False(body.Contains(VictimAddress, StringComparison.Ordinal), $"{route} leaked the victim's address: {body}");
            Assert.False(body.Contains("37.77", StringComparison.Ordinal), $"{route} leaked the victim's bot location: {body}");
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
        var addressRequestId = Guid.NewGuid();
        using var address = await client.PostAsJsonAsync(
            "/api/customer/addresses", CustomerApi.AddressBody(VictimAddress, addressRequestId, text: VictimAddress), Ct);
        var addressId = (await CustomerApi.ReadAsync<CustomerAddressResponse>(Services, address)).Id;

        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        db.LedgerEntries.Add(new LedgerEntry
        {
            CookId = victimWorld.Cook.CookId, CookCustomerId = customer.ProfileId!.Value, Type = LedgerEntryType.Adjustment, Amount = VictimLedger,
        });
        db.LocationRequests.Add(new LocationRequest
        {
            UserId = customer.UserId, BotId = victimWorld.Cook.BotId, ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
            Lat = VictimLat, Lng = 69.2, ReceivedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(Ct);
        var receiptId = await Receipts.ReceiptSeed.AddAsync(Services, victimWorld.Cook.CookId, customer.ProfileId!.Value, orderId, customer.UserId);
        return new Victim(customer, orderId, requestId, victimWorld.MenuId, addressId, addressRequestId, receiptId);
    }

    private async Task<string> SnapshotAsync(Victim victim)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        var order = await db.Orders.IgnoreQueryFilters().AsNoTracking().SingleAsync(row => row.Id == victim.OrderId, Ct);
        var items = await db.OrderItems.IgnoreQueryFilters().AsNoTracking().Where(item => item.OrderId == victim.OrderId)
            .Select(item => $"{item.MenuItemId}x{item.Qty}").ToListAsync(Ct);
        var profile = await db.CookCustomers.IgnoreQueryFilters().AsNoTracking().SingleAsync(row => row.Id == victim.Customer.ProfileId, Ct);
        var address = await db.Addresses.IgnoreQueryFilters().AsNoTracking().SingleAsync(row => row.Id == victim.AddressId, Ct);
        var location = await db.LocationRequests.AsNoTracking().SingleAsync(row => row.UserId == victim.Customer.UserId, Ct);
        var receipts = await db.PaymentReceipts.IgnoreQueryFilters().AsNoTracking().Where(row => row.OrderId == victim.OrderId)
            .Select(row => $"{row.Id}:{row.Status}").ToListAsync(Ct);
        return $"{location.Lat}|{location.ReceivedAt}|{order.Status}|{order.Total}|{order.Comment}|{order.PaymentMethod}|{string.Join(',', items)}|{profile.DefaultAddressId}|{profile.RemindersEnabled}|{profile.CanMessage}"
            + $"|{address.Name}|{address.AddressText}|{address.Active}|{string.Join(',', receipts)}";
    }

    /// <summary>
    /// Fields that name an order by id outside an order object (whose comment sentinel already gives a leak away); a
    /// bare "id" is not checked: menus, addresses and profiles have their own sequences and may share a number.
    /// </summary>
    [GeneratedRegex(@"""(?:myOrderId|existingOrderId)""\s*:\s*(?<id>\d+)")]
    private static partial Regex OrderIdField();
}
