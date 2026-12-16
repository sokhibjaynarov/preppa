using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Preppa.Api.Tests.Customers;
using Preppa.Api.Tests.Deadlines;
using static Preppa.Api.Tests.Bonuses.BonusTestKit;

namespace Preppa.Api.Tests.Bonuses;

/// <summary>
/// Bonuses on the customer side and in orders (SPEC "Har bir taomga bonus" §1.14–1.16, items 15–18, 27, 29–33): the menu
/// rows carry their bonus names, an order copies them (names) per line, a rename later never changes a placed order, a
/// changed order keeps its copy and a new line takes the current menu's bonuses.
/// </summary>
public sealed class BonusOrderTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    /// <summary>The world's Plov gets Non + Salat, Salat gets nothing.</summary>
    private async Task<(CustomerWorld World, long Non, long Salat)> WorldAsync()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var non = await SeedBonusAsync(Services, world.Cook.CookId, "Non");
        var salat = await SeedBonusAsync(Services, world.Cook.CookId, "Salat");
        await LinkAsync(Services, world.Cook.CookId, world.PlovItemId, non, salat);
        return (world, non, salat);
    }

    private static JsonNode Item(JsonNode menuOrOrder, long menuItemId, string idField = "id") =>
        menuOrOrder["items"]!.AsArray().Single(item => item![idField]!.GetValue<long>() == menuItemId)!;

    private async Task<(HttpClient Client, long OrderId)> PlaceAsync(CustomerWorld world, Guid? requestId = null, params (long Item, int Qty)[] lines)
    {
        var customer = await CustomerApi.CustomerAsync(Services, world);
        var client = fixture.CreateClient(customer.Token);
        using var response = await CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBody(requestId, lines: lines));
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        var placed = JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
        return (client, placed["order"]!["id"]!.GetValue<long>());
    }

    [Fact]
    public async Task CustomerMenu_RowsCarryTheirBonusNames_InTheCooksOrder()
    {
        var (world, _, _) = await WorldAsync();
        var customer = await CustomerApi.CustomerAsync(Services, world);
        using var client = fixture.CreateClient(customer.Token);

        var menu = await JsonAsync(client, $"/api/customer/menus/{world.MenuId}");

        Assert.Equal(["Non", "Salat"], Names(Item(menu, world.PlovItemId)["bonuses"]));
        Assert.Empty(Names(Item(menu, world.SaladItemId)["bonuses"]));
    }

    [Fact]
    public async Task Place_CopiesNamesPerLine_RenameLaterDoesNotChangeTheOrder()
    {
        var (world, non, _) = await WorldAsync();
        var (client, orderId) = await PlaceAsync(world, null, (world.PlovItemId, 2), (world.SaladItemId, 1));

        await RenameAsync(Services, world.Cook.CookId, non, "Issiq non");

        Assert.Equal([$"{world.PlovItemId}:Non", $"{world.PlovItemId}:Salat"], await SnapshotAsync(Services, orderId));
        var order = await JsonAsync(client, $"/api/customer/orders/{orderId}");
        Assert.Equal(["Non", "Salat"], Names(Item(order, world.PlovItemId, "menuItemId")["bonuses"]));
        Assert.Empty(Names(Item(order, world.SaladItemId, "menuItemId")["bonuses"]));
        using var cook = DeadlineWorld.CookClient(fixture, world.Cook);
        var orders = await JsonAsync(cook, $"/api/cook/menus/{world.MenuId}/orders");
        var cookOrder = orders["orders"]!.AsArray().Single(row => row!["id"]!.GetValue<long>() == orderId)!;
        Assert.Equal(["Non", "Salat"], Names(Item(cookOrder, world.PlovItemId, "menuItemId")["bonuses"]));
        client.Dispose();
    }

    [Fact]
    public async Task RepeatedRequest_DoesNotCopyTwice()
    {
        var (world, _, _) = await WorldAsync();
        var requestId = Guid.NewGuid();
        var customer = await CustomerApi.CustomerAsync(Services, world);
        using var client = fixture.CreateClient(customer.Token);
        long orderId = 0;
        for (var i = 0; i < 2; i++)
        {
            using var response = await CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBody(requestId, lines: [(world.PlovItemId, 1)]));
            orderId = JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!["order"]!["id"]!.GetValue<long>();
        }

        Assert.Equal(2, (await SnapshotAsync(Services, orderId)).Count);
    }

    [Fact]
    public async Task Change_KeepsTheCopy_NewLineTakesTheCurrentMenuBonuses()
    {
        var (world, non, _) = await WorldAsync();
        var (client, orderId) = await PlaceAsync(world, null, (world.PlovItemId, 1));
        await RenameAsync(Services, world.Cook.CookId, non, "Issiq non");
        var kompot = await SeedBonusAsync(Services, world.Cook.CookId, "Kompot");
        await LinkAsync(Services, world.Cook.CookId, world.SaladItemId, kompot);

        using var changed = await client.PutAsJsonAsync($"/api/customer/orders/{orderId}", new
        {
            items = new[] { new { menuItemId = world.PlovItemId, qty = 3 }, new { menuItemId = world.SaladItemId, qty = 1 } },
            paymentMethod = "cash",
        }, Ct);

        Assert.True(changed.IsSuccessStatusCode, await changed.Content.ReadAsStringAsync(Ct));
        Assert.Equal(
            [$"{world.PlovItemId}:Non", $"{world.PlovItemId}:Salat", $"{world.SaladItemId}:Kompot"],
            await SnapshotAsync(Services, orderId));
        client.Dispose();
    }

    [Fact]
    public async Task OrderWithoutCopy_HasNoBonuses_AndBonusesChangeNoMoney()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var (client, orderId) = await PlaceAsync(world, null, (world.PlovItemId, 2));
        var non = await SeedBonusAsync(Services, world.Cook.CookId, "Non");
        await LinkAsync(Services, world.Cook.CookId, world.PlovItemId, non); // linked after the order was placed

        var order = await JsonAsync(client, $"/api/customer/orders/{orderId}");

        Assert.Empty(Names(Item(order, world.PlovItemId, "menuItemId")["bonuses"]));
        Assert.Equal(60_000, order["subtotal"]!.GetValue<long>());
        client.Dispose();
    }
}
