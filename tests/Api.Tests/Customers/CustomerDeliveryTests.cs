using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Customers;
using Preppa.Api.Tests.Telegram;
using Preppa.Domain.Delivery;
using Preppa.Domain.Orders;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using static Preppa.Api.Tests.Customers.CustomerApi;

namespace Preppa.Api.Tests.Customers;

/// <summary>
/// 19-qadam on the customer's side: the cook's public terms on <c>/me</c> (never the kitchen point), the distance of
/// each address, the fee the server computes at order time, pickup without an address (also for a customer who has no
/// address at all), the radius limit, and the cook's "Tayyor" telling a pickup customer once.
/// </summary>
public sealed class CustomerDeliveryTests(ApiPostgresFixture fixture)
{
    // A kitchen point no other seeded row uses: it must never appear in a customer response.
    private const double KitchenLat = 41.2777;
    private const double KitchenLng = 69.1777;

    private IServiceProvider Services => fixture.Services;

    [Fact]
    public async Task Me_CarriesThePublicTerms_TheKitchenPointNeverLeaves()
    {
        var world = await SeedWorldAsync(Services);
        await SetTermsAsync(Services, world.Cook.CookId, Distance);
        var customer = await CustomerAsync(Services, world);
        using var client = fixture.CreateClient(customer.Token);
        var home = await AddAddressAsync(Services, client); // 5.7 km; the shared default is outside the 7 km radius
        using var placed = await PlaceAsync(client, world.MenuId, OrderBodyTo(home.Id, group: null, lines: (world.PlovItemId, 1)));
        Assert.Equal(HttpStatusCode.Created, placed.StatusCode);

        var me = JsonNode.Parse(await client.GetStringAsync("/api/customer/me", Ct))!;
        var delivery = me["cook"]!["delivery"]!;
        Assert.Equal("distance", delivery["mode"]!.GetValue<string>());
        Assert.Equal(7m, delivery["maxRadiusKm"]!.GetValue<decimal>());
        Assert.Equal("Amir Temur 12", delivery["pickup"]!["text"]!.GetValue<string>());

        foreach (var path in new[] { "/api/customer/me", "/api/customer/addresses", $"/api/customer/menus/{world.MenuId}", "/api/customer/orders" })
        {
            var body = await client.GetStringAsync(path, Ct);
            Assert.DoesNotContain("41.2777", body, StringComparison.Ordinal);
            Assert.DoesNotContain("69.1777", body, StringComparison.Ordinal);
            Assert.DoesNotContain("kitchen", body, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task Addresses_CarryTheirDistance_AndNoFeeOfTheirOwn()
    {
        var world = await SeedWorldAsync(Services);
        await SetTermsAsync(Services, world.Cook.CookId, Distance);
        var customer = await CustomerAsync(Services, world);
        using var client = fixture.CreateClient(customer.Token);

        var home = await AddAddressAsync(Services, client);

        Assert.Equal(5.7m, home.DistanceKm);
        var list = JsonNode.Parse(await client.GetStringAsync("/api/customer/addresses", Ct))!.AsArray();
        Assert.All(list, address => Assert.Null(address!["deliveryFee"]));
        Assert.Equal(9.3m, list.Single(address => address!["kind"]!.GetValue<string>() == "shared")!["distanceKm"]!.GetValue<decimal>());
    }

    [Fact]
    public async Task Order_FeeFromTheServer_PastTheRadiusIsRefused()
    {
        var world = await SeedWorldAsync(Services);
        await SetTermsAsync(Services, world.Cook.CookId, Distance);
        var customer = await CustomerAsync(Services, world);
        using var client = fixture.CreateClient(customer.Token);
        var home = await AddAddressAsync(Services, client);

        // The shared address is 9.3 km away: past the 7 km radius.
        using var far = await PlaceAsync(client, world.MenuId, OrderBodyTo(world.AddressId, null, lines: (world.PlovItemId, 1)));
        await AssertProblemAsync(far, HttpStatusCode.Conflict, "outside_radius");

        using var near = await PlaceAsync(client, world.MenuId, OrderBodyTo(home.Id, null, lines: (world.PlovItemId, 1)));
        var order = (await ReadAsync<CustomerPlacedOrderResponse>(Services, near)).Order;
        Assert.Equal((OrderFulfillment.Delivery, 5.7m, 21_400L, 51_400L, false), (order.Fulfillment, order.DeliveryKm, order.DeliveryFee, order.Total, order.CustomerPaysDriver));
    }

    /// <summary>A price in the request is not read: the server computes it, on a new order and on a change.</summary>
    [Fact]
    public async Task APriceSentByTheCustomer_ChangesNothing()
    {
        var world = await SeedWorldAsync(Services);
        await SetTermsAsync(Services, world.Cook.CookId, Distance);
        var customer = await CustomerAsync(Services, world);
        using var client = fixture.CreateClient(customer.Token);
        var home = await AddAddressAsync(Services, client);

        using var placed = await PlaceAsync(client, world.MenuId, new
        {
            clientRequestId = Guid.NewGuid(), addressId = home.Id, paymentMethod = "cash", items = new[] { new { menuItemId = world.PlovItemId, qty = 1 } },
            deliveryFee = 1, deliveryKm = 0.1, discount = 30_000, total = 1,
        });
        var order = (await ReadAsync<CustomerPlacedOrderResponse>(Services, placed)).Order;
        Assert.Equal((5.7m, 21_400L, 0L, 51_400L), (order.DeliveryKm, order.DeliveryFee, order.Discount, order.Total));

        using var changed = await client.PutAsJsonAsync($"/api/customer/orders/{order.Id}", new
        {
            paymentMethod = "cash", items = new[] { new { menuItemId = world.PlovItemId, qty = 2 } }, deliveryFee = 0, total = 0,
        }, CustomerApi.Json(Services), Ct);
        Assert.True(changed.IsSuccessStatusCode, await changed.Content.ReadAsStringAsync(Ct));
        var after = (await ReadAsync<CustomerPlacedOrderResponse>(Services, changed)).Order;
        Assert.Equal((21_400L, 81_400L), (after.DeliveryFee, after.Total));
    }


    [Fact]
    public async Task Pickup_ACustomerWithNoAddressAtAll_Orders_WithNoFee()
    {
        var world = await SeedWorldAsync(Services);
        await SetTermsAsync(Services, world.Cook.CookId, Distance);
        var customer = await CustomerAsync(Services, world, withAddress: false);
        using var client = fixture.CreateClient(customer.Token);

        using var response = await PlaceAsync(client, world.MenuId, PickupBody((world.PlovItemId, 2)));

        var order = (await ReadAsync<CustomerPlacedOrderResponse>(Services, response)).Order;
        Assert.Equal((OrderFulfillment.Pickup, (long?)null, 0L, 60_000L), (order.Fulfillment, order.AddressId, order.DeliveryFee, order.Total));
        Assert.Equal(("Amir Temur 12", "Yashil darvoza"), (order.Address.Name, order.Address.Landmark));
    }

    [Fact]
    public async Task Pickup_WhenTheCookHasNone_IsRefused_DeliveryWithoutAnAddressToo()
    {
        var world = await SeedWorldAsync(Services);
        var customer = await CustomerAsync(Services, world, withAddress: false);
        using var client = fixture.CreateClient(customer.Token);

        using var pickup = await PlaceAsync(client, world.MenuId, PickupBody((world.PlovItemId, 1)));
        await AssertProblemAsync(pickup, HttpStatusCode.Conflict, "pickup_unavailable");
        using var delivery = await PlaceAsync(client, world.MenuId, OrderBody(lines: (world.PlovItemId, 1)));
        await AssertProblemAsync(delivery, HttpStatusCode.Conflict, "address_required");
    }

    [Fact]
    public async Task Taxi_TheTotalIsTheFoodOnly()
    {
        var world = await SeedWorldAsync(Services);
        await SetTermsAsync(Services, world.Cook.CookId, terms => terms.Mode = DeliveryMode.Taxi);
        var customer = await CustomerAsync(Services, world);
        using var client = fixture.CreateClient(customer.Token);

        using var response = await PlaceAsync(client, world.MenuId, OrderBody(lines: (world.PlovItemId, 1)));

        var order = (await ReadAsync<CustomerPlacedOrderResponse>(Services, response)).Order;
        Assert.Equal((OrderFulfillment.Taxi, true, 0L, 30_000L), (order.Fulfillment, order.CustomerPaysDriver, order.DeliveryFee, order.Total));
    }

    [Fact]
    public async Task Change_ToPickupAndBack()
    {
        var world = await SeedWorldAsync(Services);
        await SetTermsAsync(Services, world.Cook.CookId, terms => { terms.PickupEnabled = true; terms.PickupText = "Amir Temur 12"; });
        var customer = await CustomerAsync(Services, world);
        using var client = fixture.CreateClient(customer.Token);
        using var placed = await PlaceAsync(client, world.MenuId, OrderBody(lines: (world.PlovItemId, 1)));
        var id = (await ReadAsync<CustomerPlacedOrderResponse>(Services, placed)).Order.Id;

        using var toPickup = await client.PutAsJsonAsync($"/api/customer/orders/{id}", new
        {
            items = new[] { new { menuItemId = world.PlovItemId, qty = 1 } }, paymentMethod = "cash", fulfillment = "pickup",
        }, Ct);
        var pickup = (await ReadAsync<CustomerPlacedOrderResponse>(Services, toPickup)).Order;
        Assert.Equal((OrderFulfillment.Pickup, (long?)null, 0L), (pickup.Fulfillment, pickup.AddressId, pickup.DeliveryFee));

        using var back = await client.PutAsJsonAsync($"/api/customer/orders/{id}", new
        {
            items = new[] { new { menuItemId = world.PlovItemId, qty = 1 } }, paymentMethod = "cash", fulfillment = "delivery", addressId = world.AddressId,
        }, Ct);
        var delivery = (await ReadAsync<CustomerPlacedOrderResponse>(Services, back)).Order;
        Assert.Equal((OrderFulfillment.Delivery, (long?)world.AddressId, 5_000L), (delivery.Fulfillment, delivery.AddressId, delivery.DeliveryFee));
    }

    [Fact]
    public async Task CookMarksAPickupOrderReady_TheCustomerIsToldOnce_ThenItIsHandedOver()
    {
        var world = await SeedWorldAsync(Services);
        await SetTermsAsync(Services, world.Cook.CookId, Distance);
        var customer = await CustomerAsync(Services, world, withAddress: false, canMessage: true);
        using var client = fixture.CreateClient(customer.Token);
        using var placed = await PlaceAsync(client, world.MenuId, PickupBody((world.PlovItemId, 1)));
        var id = (await ReadAsync<CustomerPlacedOrderResponse>(Services, placed)).Order.Id;
        using var cook = fixture.CreateClient(CookToken(Services, world.Cook));

        // Before the close the order is still being taken: not ready yet.
        using (var early = await cook.PostAsJsonAsync($"/api/cook/orders/{id}/ready", new { }, Ct))
        {
            await AssertProblemAsync(early, HttpStatusCode.Conflict, "order_not_preparing");
        }

        using (var close = await cook.PostAsJsonAsync($"/api/cook/menus/{world.MenuId}/close-now", new { }, Ct))
        {
            Assert.True(close.IsSuccessStatusCode);
        }

        var before = (await Outbox.MessagesAsync(fixture.Factory, world.Cook.BotId, customer.TelegramId)).Count;
        foreach (var _ in new[] { 1, 2 })
        {
            using var ready = await cook.PostAsJsonAsync($"/api/cook/orders/{id}/ready", new { }, Ct);
            Assert.Equal(HttpStatusCode.NoContent, ready.StatusCode);
        }

        var texts = (await Outbox.MessagesAsync(fixture.Factory, world.Cook.BotId, customer.TelegramId)).Skip(before).Select(call => call.Field("text") ?? "").ToList();
        var text = Assert.Single(texts);
        Assert.Contains("tayyor", text, StringComparison.Ordinal);
        Assert.Contains("Amir Temur 12", text, StringComparison.Ordinal);

        var mine = await GetAsync<CustomerOrderResponse>(Services, client, $"/api/customer/orders/{id}");
        Assert.NotNull(mine.ReadyAt);

        using (var complete = await cook.PostAsJsonAsync($"/api/cook/orders/{id}/complete", new { }, Ct))
        {
            Assert.Equal(HttpStatusCode.NoContent, complete.StatusCode);
        }

        Assert.Equal(OrderStatus.Delivered, (await GetAsync<CustomerOrderResponse>(Services, client, $"/api/customer/orders/{id}")).Status);
    }

    [Fact]
    public async Task Ready_IsOnlyForPickup_Complete_OnlyForPickupOrTaxi()
    {
        var world = await SeedWorldAsync(Services);
        var customer = await CustomerAsync(Services, world);
        using var client = fixture.CreateClient(customer.Token);
        using var placed = await PlaceAsync(client, world.MenuId, OrderBody(lines: (world.PlovItemId, 1)));
        var id = (await ReadAsync<CustomerPlacedOrderResponse>(Services, placed)).Order.Id;
        using var cook = fixture.CreateClient(CookToken(Services, world.Cook));
        using (var close = await cook.PostAsJsonAsync($"/api/cook/menus/{world.MenuId}/close-now", new { }, Ct))
        {
            Assert.True(close.IsSuccessStatusCode);
        }

        using var ready = await cook.PostAsJsonAsync($"/api/cook/orders/{id}/ready", new { }, Ct);
        await AssertProblemAsync(ready, HttpStatusCode.Conflict, "order_not_pickup");
        using var complete = await cook.PostAsJsonAsync($"/api/cook/orders/{id}/complete", new { }, Ct);
        await AssertProblemAsync(complete, HttpStatusCode.Conflict, "order_needs_courier");
    }

    private static void Distance(DeliveryTerms terms)
    {
        terms.Mode = DeliveryMode.Distance;
        terms.BaseFee = 10_000;
        terms.PerKmFee = 2_000;
        terms.MaxRadiusKm = 7m;
        terms.KitchenLat = KitchenLat;
        terms.KitchenLng = KitchenLng;
        terms.PickupEnabled = true;
        terms.PickupText = "Amir Temur 12";
        terms.PickupLandmark = "Yashil darvoza";
    }

    private static object PickupBody(params (long Item, int Qty)[] lines) => new
    {
        clientRequestId = Guid.NewGuid(),
        fulfillment = "pickup",
        items = lines.Select(line => new { menuItemId = line.Item, qty = line.Qty }).ToArray(),
        paymentMethod = "cash",
    };
}
