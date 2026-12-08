using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Customers;
using Oshpazim.Api.Tests.Customers;
using Oshpazim.Api.Tests.Telegram;
using Oshpazim.Domain.Users;
using static Oshpazim.Api.Tests.Deadlines.DeadlineWorld;

namespace Oshpazim.Api.Tests.Deadlines;

/// <summary>
/// Step 18: someone who picked English gets the bot's messages in English, money as "65,000 UZS" (owner, 2026-12-08):
/// the customer's order notice and the cook's deadline summary.
/// </summary>
public sealed class EnglishBotTextsTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    [Fact]
    public async Task EnglishCustomerAndCook_GetEnglishTexts_WithCommaGroupedUzs()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var customer = await CustomerApi.CustomerAsync(Services, world, firstName: "Dilnoza", canMessage: true);
        await SetLanguageAsync(customer.UserId);
        await SetLanguageAsync(world.Cook.OwnerUserId);
        using var client = fixture.CreateClient(customer.Token);

        // 2 × plov 30 000 + the IT Park delivery fee 5 000.
        using var response = await CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBody(lines: [(world.PlovItemId, 2)]));
        var placed = await CustomerApi.ReadAsync<CustomerPlacedOrderResponse>(Services, response);
        Assert.Equal(65_000, placed.Order.Total);

        var notice = Assert.Single(await Outbox.MessagesAsync(fixture.Factory, world.Cook.BotId, customer.TelegramId)).Field("text");
        Assert.Equal(
            "Your order has been accepted: Plov × 2. Total: 65,000 UZS. Address: IT Park. You can change or cancel it in the Mini App until the order deadline.",
            notice);

        await CloseMenuAsync(Services, world);

        var messages = await CookMessagesAsync(fixture, world.Cook);
        var (kitchen, packing, delivery) = (messages[^3], messages[^2], messages[^1]);
        Assert.StartsWith($"{Today(world, Services)}: order deadline summary\nOrders: 1, total 65,000 UZS\n\nKitchen list:\nPlov × 2", kitchen);
        Assert.StartsWith("Packing list:\n\nIT Park\n• Dilnoza: Plov × 2", packing);
        Assert.Contains("1. IT Park — orders: 1", delivery);
        Assert.Contains("Cash to collect: 65,000 UZS", delivery);
        Assert.DoesNotContain("so'm", string.Concat(messages), StringComparison.Ordinal);
    }

    private async Task SetLanguageAsync(long userId) =>
        await WithDbAsync(Services, async db => await db.Users.IgnoreQueryFilters()
            .Where(user => user.Id == userId)
            .ExecuteUpdateAsync(set => set.SetProperty(user => user.Language, Language.En), Ct));
}
