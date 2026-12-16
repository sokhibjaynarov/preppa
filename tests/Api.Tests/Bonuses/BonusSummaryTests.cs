using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Preppa.Api.Cooks;
using Preppa.Api.Tests.Customers;
using static Preppa.Api.Tests.Bonuses.BonusTestKit;
using static Preppa.Api.Tests.Deadlines.DeadlineWorld;

namespace Preppa.Api.Tests.Bonuses;

/// <summary>
/// Bonuses for the cook (SPEC "Har bir taomga bonus" §1.17, items 28, 34, 35): the "Xulosa" totals per bonus and per
/// order (from the orders' copies), the bot's deadline summary, "Yangi buyurtma" and "Qo'shimcha buyurtma".
/// </summary>
public sealed class BonusSummaryTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Plov: Non + Salat; Salat (dish): Qahva. Dilnoza: Plov × 2; Aziz: Plov × 1 + Salat × 3.</summary>
    private async Task<CustomerWorld> OrdersAsync()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var non = await SeedBonusAsync(Services, world.Cook.CookId, "Non");
        var salat = await SeedBonusAsync(Services, world.Cook.CookId, "Salat");
        var qahva = await SeedBonusAsync(Services, world.Cook.CookId, "Qahva");
        await LinkAsync(Services, world.Cook.CookId, world.PlovItemId, non, salat);
        await LinkAsync(Services, world.Cook.CookId, world.SaladItemId, qahva);
        await OrderAsync(fixture, world, "Dilnoza", lines: [(world.PlovItemId, 2)]);
        await OrderAsync(fixture, world, "Aziz", lines: [(world.PlovItemId, 1), (world.SaladItemId, 3)]);
        return world;
    }

    [Fact]
    public async Task SummaryEndpoint_TotalsPerBonus_AndPerPackedOrder()
    {
        var world = await OrdersAsync();
        using var cook = CookClient(fixture, world.Cook);

        var summary = await JsonAsync(cook, $"/api/cook/menus/{world.MenuId}/summary");

        Assert.Equal(
            ["Non:3", "Salat:3", "Qahva:3"],
            summary["bonuses"]!.AsArray().Select(line => $"{line!["name"]!.GetValue<string>()}:{line["qty"]!.GetValue<int>()}"));
        var packing = summary["addresses"]![0]!["packing"]!.AsArray();
        var aziz = packing.Single(order => order!["customerName"]!.GetValue<string>() == "Aziz")!;
        Assert.Equal(
            ["Non:1", "Salat:1", "Qahva:3"],
            aziz["bonuses"]!.AsArray().Select(line => $"{line!["name"]!.GetValue<string>()}:{line["qty"]!.GetValue<int>()}"));
    }

    [Fact]
    public async Task BotSummary_BonusTotalsAfterKitchen_AndUnderEachPackedOrder()
    {
        var world = await OrdersAsync();

        await CloseMenuAsync(Services, world);

        var messages = await CookMessagesAsync(fixture, world.Cook);
        var (kitchen, packing) = (messages[0], messages[1]);
        Assert.Contains("Plov × 3\nSalat × 3\n\nBonuslar: Non × 3, Salat × 3, Qahva × 3", kitchen);
        Assert.Contains("• Aziz: Plov × 1, Salat × 3\n  + Non × 1, Salat × 1, Qahva × 3", packing);
        Assert.Contains("• Dilnoza: Plov × 2\n  + Non × 2, Salat × 2", packing);
    }

    [Fact]
    public async Task NoBonuses_SummaryTextUnchanged()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        await OrderAsync(fixture, world, "Dilnoza", lines: [(world.PlovItemId, 2)]);

        await CloseMenuAsync(Services, world);

        var messages = await CookMessagesAsync(fixture, world.Cook);
        Assert.DoesNotContain("Bonuslar", string.Join("\n", messages));
        Assert.DoesNotContain("  + ", string.Join("\n", messages));
    }

    [Fact]
    public async Task NewOrderMessage_AddsTheOrdersBonuses()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var non = await SeedBonusAsync(Services, world.Cook.CookId, "Non");
        await LinkAsync(Services, world.Cook.CookId, world.PlovItemId, non);
        using var cook = CookClient(fixture, world.Cook);
        var settings = (await cook.GetFromJsonAsync<CookSettingsResponse>("/api/cook/settings", CustomerApi.Json(Services), Ct))!;
        using (var put = await cook.PutAsJsonAsync("/api/cook/settings", new { workDays = settings.WorkDays, language = "uz", notifyEachOrder = true }, CustomerApi.Json(Services), Ct))
        {
            Assert.True(put.IsSuccessStatusCode);
        }

        await OrderAsync(fixture, world, "Dilnoza", lines: [(world.PlovItemId, 2)]);

        Assert.Equal(["Yangi buyurtma: Dilnoza, IT Park: Plov × 2. Jami 65 000 so'm.\nBonuslar: Non × 2."], await CookMessagesAsync(fixture, world.Cook));
    }

    [Fact]
    public async Task LatePhoneOrder_NoteHasItsBonuses_KitchenTotalsHaveAll()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var non = await SeedBonusAsync(Services, world.Cook.CookId, "Non");
        await LinkAsync(Services, world.Cook.CookId, world.PlovItemId, non);
        await OrderAsync(fixture, world, "Dilnoza");
        await CloseMenuAsync(Services, world);
        var before = (await CookMessagesAsync(fixture, world.Cook)).Count;
        using var cook = CookClient(fixture, world.Cook);
        using var created = await PostAsync(cook, "/api/cook/customers", new { name = "Telefon mijoz", phone = Seed.ApiSeed.NextPhone(), addressId = world.AddressId });
        var phoneId = JsonNode.Parse(await created.Content.ReadAsStringAsync(Ct))!["id"]!.GetValue<long>();

        using var response = await PostAsync(cook, $"/api/cook/menus/{world.MenuId}/orders", new
        {
            clientRequestId = Guid.NewGuid(), cookCustomerId = phoneId, items = new[] { new { menuItemId = world.PlovItemId, qty = 2 } }, paymentMethod = "cash",
        });

        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        var note = Assert.Single((await CookMessagesAsync(fixture, world.Cook)).Skip(before));
        Assert.StartsWith($"Qo'shimcha buyurtma ({Today(world, Services)}): Telefon mijoz, IT Park: Plov × 2. Jami 65 000 so'm.\nBonuslar: Non × 2.\n", note);
        Assert.EndsWith("Oshxona jami endi:\nPlov × 3\n\nBonuslar: Non × 3", note);
    }
}
