using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Admin;
using Preppa.Api.Cooks;
using Preppa.Api.Customers;
using Preppa.Api.Tests.Owner;
using Preppa.Api.Tests.Telegram;
using Preppa.Domain.Menus;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;
using static Preppa.Api.Tests.Deadlines.DeadlineWorld;

namespace Preppa.Api.Tests.Customers;

/// <summary>
/// Step 17 contracts (SPEC "Setlar" → "API"): the customer menu with its sell mode, set rows (composition, separate sum,
/// saving, pool remaining, sold-out reason) and no hidden rows; order lines with kind, set id and composition for the
/// customer, the cook and the bot; the cook's sold-out refusal with reasons; the admin's top list by set.
/// </summary>
public sealed class CustomerSetsTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    private async Task<CustomerMenuResponse> MenuAsync(CustomerWorld world)
    {
        var viewer = await CustomerApi.CustomerAsync(Services, world);
        using var client = fixture.CreateClient(viewer.Token);
        return await CustomerApi.GetAsync<CustomerMenuResponse>(Services, client, $"/api/customer/menus/{world.MenuId}");
    }

    [Fact]
    public async Task Mixed_SetFirstWithComposition_SeparateSumSaving_PoolRemaining_NoHiddenRows()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: 5);
        var sets = await SetWorld.AddLunchSetAsync(Services, world, breadLimit: 7);

        var menu = await MenuAsync(world);

        Assert.Equal(MenuSellMode.Mixed, menu.SellMode);
        Assert.Equal([sets.SetRowId, world.PlovItemId, world.SaladItemId], menu.Items.Select(item => item.Id));
        var set = menu.Items[0];
        Assert.Equal(
            (MenuItemKind.Set, (long?)sets.SetId, (long?)null, "Tushlik set", SetWorld.SetPrice, (long?)38_000, (long?)2_000, (int?)3, false, (string?)null),
            (set.Kind, set.SetId, set.DishId, set.Name, set.Price, set.SeparateSum, set.Saving, set.Remaining, set.SoldOut, set.SoldOutReason));
        Assert.Equal([("Plov", 1), ("Non", 2)], set.Components!.Select(component => (component.Name, component.Qty)));
        Assert.Equal(MenuItemKind.Dish, menu.Items[1].Kind);
        Assert.Null(menu.Items[1].Components);
    }

    [Fact]
    public async Task Sets_OnlySetRows()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var sets = await SetWorld.AddLunchSetAsync(Services, world, MenuSellMode.Sets);

        var menu = await MenuAsync(world);

        Assert.Equal(MenuSellMode.Sets, menu.SellMode);
        Assert.Equal([sets.SetRowId], menu.Items.Select(item => item.Id));
        Assert.Null(menu.Items[0].Remaining);
    }

    [Fact]
    public async Task SetNotCheaper_NoSaving()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var sets = await SetWorld.AddLunchSetAsync(Services, world);
        await WithDbAsync(db => db.DailyMenuItems.IgnoreQueryFilters().Where(item => item.Id == sets.SetRowId)
            .ExecuteUpdateAsync(set => set.SetProperty(item => item.Price, 40_000L), Ct));

        var set = (await MenuAsync(world)).Items[0];

        Assert.Equal((38_000L, (long?)null), (set.SeparateSum, set.Saving));
    }

    [Theory]
    [InlineData(MenuSellMode.Mixed)]
    [InlineData(MenuSellMode.Sets)]
    public async Task ComponentRanOut_SetSoldOut_WithTheDishAsReason(MenuSellMode mode)
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        await SetWorld.AddLunchSetAsync(Services, world, mode, breadLimit: 1);

        var set = (await MenuAsync(world)).Items[0];

        Assert.Equal((true, (int?)0, "Non"), (set.SoldOut, set.Remaining, set.SoldOutReason));
    }

    [Theory]
    [InlineData(MenuSellMode.Mixed)]
    [InlineData(MenuSellMode.Sets)]
    public async Task ComponentBack_TheSetComesBack(MenuSellMode mode)
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var sets = await SetWorld.AddLunchSetAsync(Services, world, mode);
        using var cook = CookClient(fixture, world.Cook);
        var row = $"/api/cook/menus/{world.MenuId}/items/{sets.BreadRowId}";

        using (var out_ = await cook.PatchAsJsonAsync(row, new { soldOut = true }, CustomerApi.Json(Services), Ct))
        {
            Assert.True(out_.IsSuccessStatusCode, await out_.Content.ReadAsStringAsync(Ct));
        }

        var gone = (await MenuAsync(world)).Items.Single(item => item.Id == sets.SetRowId);
        Assert.Equal((true, "Non"), (gone.SoldOut, gone.SoldOutReason));

        using (var back = await cook.PatchAsJsonAsync(row, new { soldOut = false }, CustomerApi.Json(Services), Ct))
        {
            Assert.True(back.IsSuccessStatusCode, await back.Content.ReadAsStringAsync(Ct));
        }

        var set = (await MenuAsync(world)).Items.Single(item => item.Id == sets.SetRowId);
        Assert.Equal((false, (string?)null), (set.SoldOut, set.SoldOutReason));
    }

    [Fact]
    public async Task PromotingTheHiddenDish_ShowsItToTheCustomerOnItsOwn()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: 5);
        var sets = await SetWorld.AddLunchSetAsync(Services, world);
        await WithDbAsync(db => db.DailyMenuItems.IgnoreQueryFilters().Where(item => item.Id == world.PlovItemId)
            .ExecuteUpdateAsync(set => set.SetProperty(item => item.Listed, false), Ct));
        Assert.DoesNotContain((await MenuAsync(world)).Items, item => item.Id == world.PlovItemId);
        using var cook = CookClient(fixture, world.Cook);

        using var promoted = await PostAsync(cook, $"/api/cook/menus/{world.MenuId}/items", new { dishId = world.PlovDishId, price = 99_000 });
        Assert.True(promoted.IsSuccessStatusCode, await promoted.Content.ReadAsStringAsync(Ct));

        var menu = await MenuAsync(world);
        var plov = Assert.Single(menu.Items, item => item.DishId == world.PlovDishId);
        Assert.Equal((world.PlovItemId, MenuItemKind.Dish, 30_000L, (int?)5), (plov.Id, plov.Kind, plov.Price, plov.Remaining));
        Assert.Contains(menu.Items, item => item.Id == sets.SetRowId);
    }

    /// <summary>The menu keeps its own copy of a set: a later catalog change reaches neither it nor the orders on it.</summary>
    [Fact]
    public async Task PublishedSet_CatalogEditedAndDishArchived_MenuAndOrdersStayAsTheyWere()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var sets = await SetWorld.AddLunchSetAsync(Services, world);
        var customer = await CustomerApi.CustomerAsync(Services, world);
        using var client = fixture.CreateClient(customer.Token);
        using var placed = await CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBody(lines: [(sets.SetRowId, 1)]));
        var order = (await CustomerApi.ReadAsync<CustomerPlacedOrderResponse>(Services, placed)).Order.Id;
        using var cook = CookClient(fixture, world.Cook);
        // The set's description is words and follows the catalog, as a dish's does; "archived" only marks the catalog dish.
        static string Sold(string body) => System.Text.RegularExpressions.Regex.Replace(body, "\"(description\":(null|\"[^\"]*\")|archived\":(true|false)),?", "");
        async Task<string[]> SnapshotAsync() =>
        [
            Sold(await client.GetStringAsync($"/api/customer/menus/{world.MenuId}", Ct)),
            Sold(await client.GetStringAsync("/api/customer/orders", Ct)),
            Sold(await cook.GetStringAsync($"/api/cook/menus/{world.MenuId}", Ct)),
            Sold(await cook.GetStringAsync($"/api/cook/menus/{world.MenuId}/orders", Ct)),
        ];
        var before = await SnapshotAsync();

        using var edited = await cook.PutAsJsonAsync(
            $"/api/cook/sets/{sets.SetId}", Cooks.SetEndpointsTests.SetBody("Tushlik set", 50_000, (world.PlovDishId, 2)), CustomerApi.Json(Services), Ct);
        Assert.True(edited.IsSuccessStatusCode, await edited.Content.ReadAsStringAsync(Ct));
        using var archived = await PostAsync(cook, $"/api/cook/dishes/{sets.BreadDishId}/archive", new { });
        Assert.True(archived.IsSuccessStatusCode, await archived.Content.ReadAsStringAsync(Ct));

        Assert.Equal(before, await SnapshotAsync());
        Assert.Contains("Tushlik set", before[0], StringComparison.Ordinal);
        Assert.Contains("\"Non\"", before[1], StringComparison.Ordinal);
        Assert.Contains($"\"id\":{order},", before[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task HiddenRow_OrderRefused_ItemNotOnMenu()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var sets = await SetWorld.AddLunchSetAsync(Services, world);
        var customer = await CustomerApi.CustomerAsync(Services, world);
        using var client = fixture.CreateClient(customer.Token);

        using var response = await CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBody(lines: [(sets.BreadRowId, 1)]));

        await CustomerApi.AssertProblemAsync(response, HttpStatusCode.BadRequest, "item_not_on_menu");
    }

    [Fact]
    public async Task CustomerOrder_SetLineWithComposition_InResponseHistoryAndBotMessage()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var sets = await SetWorld.AddLunchSetAsync(Services, world);
        var customer = await CustomerApi.CustomerAsync(Services, world, canMessage: true);
        using var client = fixture.CreateClient(customer.Token);

        using var response = await CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBody(lines: [(sets.SetRowId, 2), (world.SaladItemId, 1)]));

        var order = (await CustomerApi.ReadAsync<CustomerPlacedOrderResponse>(Services, response)).Order;
        Assert.Equal([world.SaladItemId, sets.SetRowId], order.Items.Select(item => item.MenuItemId)); // menu item order, as before
        var set = order.Items[1];
        AssertSetLine(set.Kind, set.SetId, set.Components, sets);
        Assert.Equal(("Tushlik set", (long?)null, 2, SetWorld.SetPrice), (set.Name, set.DishId, set.Qty, set.UnitPrice));
        Assert.Equal((MenuItemKind.Dish, (long?)world.SaladDishId, (List<MenuSetComponentResponse>?)null), (order.Items[0].Kind, order.Items[0].DishId, order.Items[0].Components));

        var history = await CustomerApi.GetAsync<CustomerOrdersPage>(Services, client, "/api/customer/orders");
        var line = history.Orders.Single(row => row.Id == order.Id).Items[1];
        AssertSetLine(line.Kind, line.SetId, line.Components, sets);

        var message = Assert.Single(await Outbox.MessagesAsync(fixture.Factory, world.Cook.BotId, customer.TelegramId));
        Assert.StartsWith("Buyurtmangiz qabul qilindi: Tushlik set × 2, Salat × 1. Jami: 89 000 so'm.", message.Field("text"));
    }

    [Fact]
    public async Task CookOrder_SetLineWithComposition_SoldOutRefusalCarriesReasons()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var sets = await SetWorld.AddLunchSetAsync(Services, world, breadLimit: 2);
        using var cook = CookClient(fixture, world.Cook);
        var phone = await CustomerApi.ReadAsync<CookCustomerResponse>(Services, await PostAsync(
            cook, "/api/cook/customers", new { name = "Telefon mijoz", phone = Seed.ApiSeed.NextPhone(), addressId = world.AddressId }));

        var placed = await CustomerApi.ReadAsync<PlacedOrderResponse>(Services, await PostAsync(cook, $"/api/cook/menus/{world.MenuId}/orders", new
        {
            clientRequestId = Guid.NewGuid(), cookCustomerId = phone.Id, items = new[] { new { menuItemId = sets.SetRowId, qty = 1 } }, paymentMethod = "cash",
        }));
        var line = Assert.Single(placed.Order.Items);
        AssertSetLine(line.Kind, line.SetId, line.Components, sets);
        Assert.Equal("Tushlik set", line.Name);

        var other = await CustomerApi.ReadAsync<CookCustomerResponse>(Services, await PostAsync(
            cook, "/api/cook/customers", new { name = "Ikkinchi", phone = Seed.ApiSeed.NextPhone(), addressId = world.AddressId }));
        using var refused = await PostAsync(cook, $"/api/cook/menus/{world.MenuId}/orders", new
        {
            clientRequestId = Guid.NewGuid(), cookCustomerId = other.Id, items = new[] { new { menuItemId = sets.SetRowId, qty = 1 } }, paymentMethod = "cash",
        });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var problem = JsonNode.Parse(await refused.Content.ReadAsStringAsync(Ct))!;
        Assert.Equal("sold_out", problem["code"]!.GetValue<string>());
        Assert.Equal(sets.SetRowId, problem["menuItemIds"]![0]!.GetValue<long>());
        Assert.Equal("Non", problem["soldOutLines"]![0]!["reason"]!.GetValue<string>());
    }

    [Fact]
    public async Task Admin_TopDishes_RankASetByName()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var sets = await SetWorld.AddLunchSetAsync(Services, world);
        await OrderAsync(fixture, world, "Dilnoza", lines: [(sets.SetRowId, 3), (world.PlovItemId, 1)]);
        await StatsSeed.RefreshAsync(Services);
        using var admin = fixture.CreateClient(await StatsSeed.AdminTokenAsync(Services, AdminRole.Support));

        var activity = (await admin.GetFromJsonAsync<CookActivityResponse>($"/api/admin/cooks/{world.Cook.CookId}/activity", CustomerApi.Json(Services), Ct))!;

        Assert.Equal([new TopDish("Tushlik set", 3, 3 * SetWorld.SetPrice, IsSet: true), new TopDish("Plov", 1, 30_000)], activity.TopDishes);
    }

    [Fact]
    public async Task CookMenu_RowsCarryPoolRemainingAndReason()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: 5);
        var sets = await SetWorld.AddLunchSetAsync(Services, world, breadLimit: 1);
        using var cook = CookClient(fixture, world.Cook);

        var menu = (await cook.GetFromJsonAsync<MenuResponse>($"/api/cook/menus/{world.MenuId}", CustomerApi.Json(Services), Ct))!;

        var set = menu.Items.Single(item => item.Id == sets.SetRowId);
        Assert.Equal(((int?)0, true, "Non"), (set.Remaining, set.SoldOut || set.Remaining == 0, set.SoldOutReason));
        var plov = menu.Items.Single(item => item.Id == world.PlovItemId);
        Assert.Equal(((int?)5, (string?)null), (plov.Remaining, plov.SoldOutReason));
        Assert.False(menu.Items.Single(item => item.Id == sets.BreadRowId).Listed);
    }

    private static void AssertSetLine(MenuItemKind kind, long? setId, List<MenuSetComponentResponse>? components, SetMenu sets)
    {
        Assert.Equal((MenuItemKind.Set, (long?)sets.SetId), (kind, setId));
        Assert.Equal([("Plov", 1), ("Non", 2)], components!.Select(component => (component.Name, component.Qty)));
    }

    private async Task WithDbAsync(Func<PreppaDbContext, Task> action)
    {
        await using var scope = Services.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<PreppaDbContext>());
    }
}
