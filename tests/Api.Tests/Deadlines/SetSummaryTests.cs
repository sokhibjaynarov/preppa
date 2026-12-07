using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Cooks;
using Oshpazim.Api.Deadlines;
using Oshpazim.Api.Tests.Customers;
using Oshpazim.Domain.Users;
using static Oshpazim.Api.Tests.Deadlines.DeadlineWorld;

namespace Oshpazim.Api.Tests.Deadlines;

/// <summary>
/// Step 17 summary (SPEC "Setlar" → "Xulosa va ro'yxatlar"): sold sets, the kitchen total per dish with its sources
/// (sets and alone; hidden rows count under the same dish), a set as one packing line with its composition.
/// </summary>
public sealed class SetSummaryTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    /// <summary>Dilnoza: 2 sets + 1 plov; Aziz: 3 sets + 3 plov + 1 salat; Bekzod (cancelled): 4 sets.</summary>
    private async Task<(CustomerWorld World, SetMenu Sets)> OrdersAsync()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var sets = await SetWorld.AddLunchSetAsync(Services, world);
        await OrderAsync(fixture, world, "Dilnoza", lines: [(sets.SetRowId, 2), (world.PlovItemId, 1)]);
        await OrderAsync(fixture, world, "Aziz", lines: [(sets.SetRowId, 3), (world.PlovItemId, 3), (world.SaladItemId, 1)]);
        var (_, cancelled) = await OrderAsync(fixture, world, "Bekzod", lines: [(sets.SetRowId, 4)]);
        using var cook = CookClient(fixture, world.Cook);
        using var cancel = await PostAsync(cook, $"/api/cook/orders/{cancelled}/cancel", new { });
        cancel.EnsureSuccessStatusCode();
        return (world, sets);
    }

    [Fact]
    public async Task Load_SoldSetsAndKitchenTotalPerDish_WithSources()
    {
        var (world, sets) = await OrdersAsync();

        var data = await Services.CreateScope().ServiceProvider.GetRequiredService<DeadlineSummary>().LoadAsync(world.MenuId, world.Cook.CookId, Ct);

        Assert.Equal([("Tushlik set", 5)], data.SoldSets.Select(line => (line.Name, line.Qty)));
        var kitchen = data.Kitchen.ToDictionary(line => line.Name);
        Assert.Equal(9, kitchen["Plov"].Qty);
        Assert.Equal([("Tushlik set", 5), (null, 4)], kitchen["Plov"].Sources.Select(source => (source.SetName, source.Qty)));
        Assert.Equal((10, sets.BreadDishId), (kitchen["Non"].Qty, kitchen["Non"].DishId)); // the hidden row's dish
        Assert.Equal(1, kitchen["Salat"].Qty);
    }

    [Fact]
    public async Task BotSummary_ListsSetsKitchenTotalsAndSetPacking_InUzbek()
    {
        var (world, _) = await OrdersAsync();

        await CloseMenuAsync(Services, world);

        var messages = await CookMessagesAsync(fixture, world.Cook);
        var (kitchen, packing) = (messages[0], messages[1]);
        Assert.Contains("Sotilgan setlar:\nTushlik set × 5", kitchen);
        Assert.Contains("Pishirish uchun jami:", kitchen);
        Assert.Contains("Plov × 9 (Tushlik set: 5 · alohida: 4)", kitchen);
        Assert.Contains("Non × 10 (Tushlik set: 10)", kitchen);
        Assert.Contains("Salat × 1", kitchen);
        Assert.DoesNotContain("Salat × 1 (", kitchen); // only alone: no sources
        Assert.Contains("• Dilnoza: Tushlik set × 2 (tarkibi: Plov, Non × 2), Plov × 1", packing);
    }

    [Fact]
    public async Task SummaryEndpoint_HasSetsKitchenByDishAndSetPackingLines()
    {
        var (world, sets) = await OrdersAsync();
        using var cook = CookClient(fixture, world.Cook);

        var summary = (await cook.GetFromJsonAsync<MenuSummaryResponse>($"/api/cook/menus/{world.MenuId}/summary", CustomerApi.Json(Services), Ct))!;

        Assert.Equal([(sets.SetRowId, "Tushlik set", 5)], summary.Sets.Select(line => (line.MenuItemId, line.Name, line.Qty)));
        var plov = Assert.Single(summary.Kitchen, line => line.DishId == world.PlovDishId);
        Assert.Equal((9, 2), (plov.Qty, plov.Sources.Count));
        var dilnoza = Assert.Single(summary.Addresses.Single().Packing, order => order.CustomerName == "Dilnoza");
        var setLine = Assert.Single(dilnoza.Items, item => item.IsSet);
        Assert.Equal([("Plov", 1), ("Non", 2)], setLine.Components.Select(component => (component.Name, component.Qty)));
    }

    [Fact]
    public async Task NoSets_KitchenStaysAsBefore()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        await OrderAsync(fixture, world, "Dilnoza");

        await CloseMenuAsync(Services, world);

        var kitchen = (await CookMessagesAsync(fixture, world.Cook))[0];
        Assert.Contains("Oshxona ro'yxati:\nPlov × 1", kitchen);
        Assert.DoesNotContain("Sotilgan setlar", kitchen);
        Assert.DoesNotContain("Pishirish uchun jami", kitchen);
    }

    [Fact]
    public async Task Russian_SetTexts()
    {
        var (world, _) = await OrdersAsync();

        var messages = await Services.CreateScope().ServiceProvider.GetRequiredService<DeadlineSummary>()
            .RenderAsync(world.MenuId, world.Cook.CookId, Language.Ru, Ct);

        Assert.Contains("Продано сетов:\nTushlik set × 5", messages[0]);
        Assert.Contains("Plov × 9 (Tushlik set: 5 · отдельно: 4)", messages[0]);
        Assert.Contains("состав: Plov, Non × 2", messages[1]);
    }

    [Fact]
    public async Task LatePhoneSetOrder_NoteRepeatsTheKitchenWithSets()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var sets = await SetWorld.AddLunchSetAsync(Services, world);
        await OrderAsync(fixture, world, "Dilnoza");
        await CloseMenuAsync(Services, world);
        var before = (await CookMessagesAsync(fixture, world.Cook)).Count;
        using var cook = CookClient(fixture, world.Cook);
        var phone = await CustomerApi.ReadAsync<CookCustomerResponse>(Services, await PostAsync(
            cook, "/api/cook/customers", new { name = "Telefon mijoz", phone = Seed.ApiSeed.NextPhone(), addressId = world.AddressId }));

        using var response = await PostAsync(cook, $"/api/cook/menus/{world.MenuId}/orders", new
        {
            clientRequestId = Guid.NewGuid(), cookCustomerId = phone.Id, items = new[] { new { menuItemId = sets.SetRowId, qty = 1 } }, paymentMethod = "cash",
        });

        response.EnsureSuccessStatusCode();
        var note = Assert.Single((await CookMessagesAsync(fixture, world.Cook)).Skip(before));
        Assert.Contains("Telefon mijoz, IT Park: Tushlik set × 1.", note);
        Assert.EndsWith("Oshxona jami endi:\nSotilgan setlar:\nTushlik set × 1\n\nPishirish uchun jami:\nPlov × 2 (Tushlik set: 1 · alohida: 1)\nNon × 2 (Tushlik set: 2)", note);
    }
}
