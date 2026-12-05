using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Oshpazim.Api.Addresses;
using Oshpazim.Api.Cooks;
using Oshpazim.Api.Customers;
using Oshpazim.Api.Tests.Customers;
using Oshpazim.Domain.Cooks;
using Oshpazim.Infrastructure.Persistence;
using static Oshpazim.Api.Tests.Deadlines.DeadlineWorld;

namespace Oshpazim.Api.Tests.Deadlines;

/// <summary>
/// Step 9: the summary (screen and bot messages) lists every stop of the menu, shared and personal, from the orders'
/// address snapshots (SPEC acceptance Q4): shared ones by name, then personal ones by the customer's name; phones are
/// the contact person's (shared) or the customer's (personal); points for the map, none for a text-only address.
/// </summary>
public sealed class AddressSummaryTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    [Fact]
    public async Task Summary_StopsFromSnapshots_SharedThenPersonal_WithPhonesAndPoints()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: 10);
        using var cook = CookClient(fixture, world.Cook);
        var json = Services.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions;

        // Shared: Dilnoza at IT Park (the world's default).
        await OrderAsync(fixture, world, "Dilnoza");

        // Personal, Telegram customer: Bobur's own "Uy" with a point.
        var bobur = await CustomerApi.CustomerAsync(Services, world, firstName: "Bobur");
        using (var client = fixture.CreateClient(bobur.Token))
        {
            using var created = await client.PostAsJsonAsync("/api/customer/addresses", CustomerApi.AddressBody("Uy", text: "Yunusobod 4"), Ct);
            var home = await CustomerApi.ReadAsync<CustomerAddressResponse>(Services, created);
            using var placed = await CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBodyTo(home.Id, null, lines: [(world.PlovItemId, 1)]));
            placed.EnsureSuccessStatusCode();
        }

        // Personal, phone customer: Aziza, text only, entered by the cook.
        var aziza = await PostAsync<CookCustomerResponse>(cook, json, "/api/cook/customers", new { name = "Aziza", phone = "90 444 55 66" });
        var azizaHome = await PostAsync<PersonalAddressResponse>(
            cook, json, $"/api/cook/customers/{aziza.Id}/addresses", new { name = "Uy", addressText = "Chilonzor 5-kvartal" });
        await PostAsync<PlacedOrderResponse>(cook, json, $"/api/cook/menus/{world.MenuId}/orders", new
        {
            clientRequestId = Guid.NewGuid(), cookCustomerId = aziza.Id, addressId = azizaHome.Id,
            items = new[] { new { menuItemId = world.PlovItemId, qty = 1 } }, paymentMethod = "cash",
        });

        // The cook renames IT Park afterwards: the placed orders keep the old copy.
        using (var edit = await cook.PutAsJsonAsync($"/api/cook/addresses/{world.AddressId}", new
        {
            name = "Yangi bino", lat = 41.35, lng = 69.33, addressText = "Boshqa ko'cha", deliveryFee = 5_000,
        }, json, Ct))
        {
            edit.EnsureSuccessStatusCode();
        }

        var summary = (await cook.GetFromJsonAsync<MenuSummaryResponse>($"/api/cook/menus/{world.MenuId}/summary", json, Ct))!;

        Assert.Equal(
            [(AddressKind.Shared, "IT Park"), (AddressKind.Personal, "Aziza"), (AddressKind.Personal, "Bobur")],
            summary.Addresses.Select(stop => (stop.Kind, stop.Kind == AddressKind.Shared ? stop.Name : stop.ContactName)));
        var shared = summary.Addresses[0];
        Assert.Equal((CustomerApi.AddressContactPhone, (double?)41.3111), (shared.ContactPhone, shared.Lat));
        var azizaStop = summary.Addresses[1];
        Assert.Equal(("+998904445566", (double?)null, "Chilonzor 5-kvartal"), (azizaStop.ContactPhone, azizaStop.Lat, azizaStop.AddressText));
        var boburStop = summary.Addresses[2];
        Assert.Equal((await PhoneAsync(bobur.UserId), (double?)41.2995, "2", "4", "12"), (boburStop.ContactPhone, boburStop.Lat, boburStop.Entrance, boburStop.Floor, boburStop.Apartment));

        // The bot summary: the same stops, from the copies.
        await CloseMenuAsync(Services, world);
        var delivery = (await CookMessagesAsync(fixture, world.Cook)).Last();
        Assert.Contains("IT Park", delivery);
        Assert.DoesNotContain("Yangi bino", delivery);
        Assert.Contains("Chilonzor 5-kvartal", delivery);
        Assert.Contains("Manzil: Yunusobod 4, kirish 2, 4-qavat, xonadon 12, mo'ljal: Korzinka yonida, Domofon 12", delivery); // D1
        Assert.Contains("+998904445566", delivery);
        Assert.True(delivery.IndexOf("IT Park", StringComparison.Ordinal) < delivery.IndexOf("Aziza", StringComparison.Ordinal));
        Assert.True(delivery.IndexOf("Aziza", StringComparison.Ordinal) < delivery.IndexOf("Bobur", StringComparison.Ordinal));
    }

    /// <summary>"Bugun" and <c>/today</c>: bonus progress only for shared addresses; personal orders are only counted.</summary>
    [Fact]
    public async Task Today_BonusProgressOnlyForSharedAddresses()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: 10);
        await RuleAsync(Services, world.Cook.CookId, Domain.Bonuses.BonusType.Gift, 1, "{\"text\": \"Kompot\"}");
        await OrderAsync(fixture, world, "Dilnoza");
        var bobur = await CustomerApi.CustomerAsync(Services, world, firstName: "Bobur");
        using (var client = fixture.CreateClient(bobur.Token))
        {
            using var created = await client.PostAsJsonAsync("/api/customer/addresses", CustomerApi.AddressBody("Uy"), Ct);
            var home = await CustomerApi.ReadAsync<CustomerAddressResponse>(Services, created);
            using var placed = await CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBodyTo(home.Id, null, lines: [(world.PlovItemId, 1)]));
            placed.EnsureSuccessStatusCode();
        }

        using var cook = CookClient(fixture, world.Cook);
        var json = Services.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions;
        var today = (await cook.GetFromJsonAsync<TodayResponse>("/api/cook/today", json, Ct))!;

        Assert.Equal(2, today.Orders);
        Assert.Equal(1, today.PersonalOrders);
        var progress = Assert.Single(today.Addresses);
        Assert.Equal((world.AddressId, 1), (progress.AddressId, progress.Orders));
    }

    /// <summary>"Buyurtmalar": each order shows its copy; personal stops are grouped under the customer.</summary>
    [Fact]
    public async Task OrdersList_ShowsTheCopy_AndGroupsPersonalStopsByCustomer()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: 10);
        using var cook = CookClient(fixture, world.Cook);
        var json = Services.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions;
        await OrderAsync(fixture, world, "Dilnoza");
        var aziza = await PostAsync<CookCustomerResponse>(cook, json, "/api/cook/customers", new { name = "Aziza", phone = "90 444 55 67" });
        var home = await PostAsync<PersonalAddressResponse>(
            cook, json, $"/api/cook/customers/{aziza.Id}/addresses", new { name = "Uy", addressText = "Chilonzor 5-kvartal" });
        await PostAsync<PlacedOrderResponse>(cook, json, $"/api/cook/menus/{world.MenuId}/orders", new
        {
            clientRequestId = Guid.NewGuid(), cookCustomerId = aziza.Id, addressId = home.Id,
            items = new[] { new { menuItemId = world.PlovItemId, qty = 1 } }, paymentMethod = "cash",
        });
        using (var edit = await cook.PutAsJsonAsync($"/api/cook/addresses/{world.AddressId}", new
        {
            name = "Yangi bino", lat = 41.35, lng = 69.33, deliveryFee = 5_000,
        }, json, Ct))
        {
            edit.EnsureSuccessStatusCode();
        }

        var list = (await cook.GetFromJsonAsync<MenuOrdersResponse>($"/api/cook/menus/{world.MenuId}/orders", json, Ct))!;

        Assert.Equal(["IT Park", "Uy"], list.Orders.Select(order => order.AddressName));
        Assert.Equal((AddressKind.Personal, "Chilonzor 5-kvartal"), (list.Orders[1].Address.Kind, list.Orders[1].Address.AddressText));
        Assert.Equal(["IT Park", "Aziza (Uy)"], list.Addresses.Select(stop => stop.Name));
    }

    private static async Task<T> PostAsync<T>(HttpClient client, JsonSerializerOptions json, string path, object body)
    {
        using var response = await client.PostAsJsonAsync(path, body, json, Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{path}: {(int)response.StatusCode} {text}");
        return JsonSerializer.Deserialize<T>(text, json)!;
    }

    private async Task<string?> PhoneAsync(long userId)
    {
        await using var scope = Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().Users.IgnoreQueryFilters()
            .Where(user => user.Id == userId).Select(user => user.Phone).SingleAsync(Ct);
    }
}
