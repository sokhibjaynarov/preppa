using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Tests.Customers;
using Preppa.Api.Tests.Telegram;
using Preppa.Domain.Users;
using static Preppa.Api.Tests.Deadlines.DeadlineWorld;

namespace Preppa.Api.Tests.Courier;

/// <summary>
/// Step 13 decision 10 (SPEC "Kuryer" 4–5): "Yo'lga chiqdim" and "Yetkazildi" tell each customer whose order moved,
/// once per customer (one live order per menu, grouped anyway), from the cook's bot, in the customer's language, with no
/// address or phone in the text. Only customers the bot may write to; pressing again sends nothing more.
/// </summary>
public sealed class CourierNotificationTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    private readonly Dictionary<long, int> _before = [];

    /// <summary>Messages since <see cref="BaselineAsync"/> (placing the order already sent "Buyurtmangiz qabul qilindi").</summary>
    private async Task<List<string>> TextsAsync(CourierWorld world, SeededCustomer customer) =>
        [.. (await Outbox.MessagesAsync(fixture.Factory, world.World.Cook.BotId, customer.TelegramId))
            .Skip(_before.GetValueOrDefault(customer.TelegramId)).Select(call => call.Field("text") ?? "")];

    private async Task BaselineAsync(CourierWorld world)
    {
        foreach (var customer in new[] { world.Dilnoza, world.Sardor, world.Kamola, world.Bobur })
        {
            _before[customer.TelegramId] = (await Outbox.MessagesAsync(fixture.Factory, world.World.Cook.BotId, customer.TelegramId)).Count;
        }
    }

    private Task<string> CookNameAsync(CourierWorld world) =>
        CourierWorld.WithDbAsync(Services, world.CookId, db => db.Cooks.Select(cook => cook.DisplayName).SingleAsync(Ct));

    private static async Task PostAsync(HttpClient client, string path, object body)
    {
        using var response = await client.PostAsJsonAsync(path, body, Ct);
        Assert.True(response.IsSuccessStatusCode, $"{path}: {(int)response.StatusCode}");
    }

    [Fact]
    public async Task Depart_TellsEachCustomerOnce_InTheirLanguage_AndNotTwice()
    {
        var world = await CourierWorld.CreateAsync(fixture, canMessage: true);
        await CourierWorld.WithDbAsync(Services, world.CookId, db => db.Users.IgnoreQueryFilters().Where(user => user.Id == world.Bobur.UserId)
            .ExecuteUpdateAsync(set => set.SetProperty(user => user.Language, Language.Ru), Ct));
        var (_, token) = await world.LinkAsync(Services, world.ItParkId, world.BoburHomeId);
        using var client = CourierWorld.Client(fixture, token);
        var cook = await CookNameAsync(world);
        await BaselineAsync(world);

        await PostAsync(client, "/api/courier/depart", new { });
        await PostAsync(client, "/api/courier/depart", new { });

        Assert.Equal([$"{cook}: buyurtmangiz yo'lga chiqdi."], await TextsAsync(world, world.Dilnoza));
        Assert.Equal([$"{cook}: buyurtmangiz yo'lga chiqdi."], await TextsAsync(world, world.Sardor));
        Assert.Equal([$"{cook}: ваш заказ в пути."], await TextsAsync(world, world.Bobur));
        Assert.Empty(await TextsAsync(world, world.Kamola));
    }

    [Fact]
    public async Task Deliver_OrderThenStop_OneMessageEach_NoAddressOrPhone()
    {
        var world = await CourierWorld.CreateAsync(fixture, canMessage: true);
        var (_, token) = await world.LinkAsync(Services, world.ItParkId, world.BoburHomeId);
        using var client = CourierWorld.Client(fixture, token);
        var cook = await CookNameAsync(world);
        await BaselineAsync(world);
        var delivered = $"{cook}: buyurtmangiz yetkazildi. Yoqimli ishtaha!";

        await PostAsync(client, "/api/courier/deliver", new { orderIds = new[] { world.DilnozaOrder } });
        await PostAsync(client, "/api/courier/deliver", new { addressId = world.ItParkId });
        await PostAsync(client, "/api/courier/deliver", new { addressId = world.BoburHomeId });
        await PostAsync(client, "/api/courier/deliver", new { addressId = world.BoburHomeId });

        Assert.Equal([delivered], await TextsAsync(world, world.Dilnoza));
        Assert.Equal([delivered], await TextsAsync(world, world.Sardor));
        var bobur = Assert.Single(await TextsAsync(world, world.Bobur));
        foreach (var secret in new[] { "IT Park", "Uy", CourierWorld.HomeText, CustomerApi.AddressContactPhone, await world.PhoneAsync(Services, world.Bobur) })
        {
            Assert.DoesNotContain(secret, bobur);
        }
    }

    [Fact]
    public async Task OnTheWay_IsNotSentHoursLater_DeliveredIs()
    {
        var world = await CourierWorld.CreateAsync(fixture, canMessage: true);
        var (_, token) = await world.LinkAsync(Services, world.ItParkId);
        using var client = CourierWorld.Client(fixture, token);
        await BaselineAsync(world);

        await PostAsync(client, "/api/courier/depart", new { });
        await PostAsync(client, "/api/courier/deliver", new { orderIds = new[] { world.DilnozaOrder } });

        var sent = await CourierWorld.WithDbAsync(Services, world.CookId, db => db.OutboxMessages.AsNoTracking()
            .Where(row => row.ChatId == world.Dilnoza.TelegramId).OrderBy(row => row.Id).Skip(_before[world.Dilnoza.TelegramId])
            .Select(row => new { row.CreatedAt, row.ExpiresAt }).ToListAsync(Ct));
        Assert.Equal(2, sent.Count);
        Assert.InRange((sent[0].ExpiresAt - sent[0].CreatedAt)!.Value, TimeSpan.FromMinutes(119), TimeSpan.FromMinutes(121));
        Assert.Null(sent[1].ExpiresAt);
    }

    [Fact]
    public async Task CustomersTheBotMayNotWrite_GetNothing()
    {
        var world = await CourierWorld.CreateAsync(fixture, canMessage: false);
        var (_, token) = await world.LinkAsync(Services, world.ItParkId, world.BoburHomeId);
        using var client = CourierWorld.Client(fixture, token);
        await BaselineAsync(world);

        await PostAsync(client, "/api/courier/depart", new { });
        await PostAsync(client, "/api/courier/deliver", new { addressId = world.ItParkId });

        Assert.Empty(await TextsAsync(world, world.Dilnoza));
        Assert.Empty(await TextsAsync(world, world.Bobur));
    }
}
