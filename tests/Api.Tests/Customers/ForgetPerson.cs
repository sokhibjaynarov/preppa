using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Auth;
using Preppa.Api.Cooks;
using Preppa.Api.Customers;
using Preppa.Api.Tests.Auth;
using Preppa.Api.Tests.Courier;
using Preppa.Api.Tests.Seed;
using Preppa.Api.Tests.Telegram;
using Preppa.Domain;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;
using Preppa.Infrastructure.Courier;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using static Preppa.Api.Tests.Deadlines.DeadlineWorld;

namespace Preppa.Api.Tests.Customers;

/// <summary>
/// A person whose every value is found nowhere else in the database, so <see cref="PersonalDataScan"/> can look for them:
/// one tag in each name and text, and a Telegram id, phone and point of their own. They do what people do, through the API
/// and the bot webhooks.
/// </summary>
internal sealed record ForgetPerson(string Tag, long TelegramId, string Phone, double Lat, double Lng)
{
    /// <summary>What the person is called in Telegram.</summary>
    public string Name => "Ismi" + Tag;

    /// <summary>What the cook typed for them.</summary>
    public string TypedName => "Mijoz" + Tag;

    public string Username => "user_" + Tag;

    /// <summary>What must be found nowhere once their data is erased.</summary>
    public IReadOnlyCollection<string> Values =>
    [
        Tag,
        TelegramId.ToString(CultureInfo.InvariantCulture),
        Phone[1..],
        Lat.ToString(CultureInfo.InvariantCulture),
        Lng.ToString(CultureInfo.InvariantCulture),
    ];

    public static ForgetPerson New() => new(
        Guid.NewGuid().ToString("N")[..16],
        // Far from the seeded ids: a short number could be a part of another one.
        5_100_000_000 + Random.Shared.NextInt64(800_000_000),
        ApiSeed.NextPhone(),
        Point(41.2),
        Point(69.2));

    public object Address(string label = "Uy", Guid? requestId = null) => new
    {
        clientRequestId = requestId ?? Guid.NewGuid(),
        name = label + Tag,
        lat = Lat,
        lng = Lng,
        addressText = "Kocha" + Tag,
        entrance = "Podyezd" + Tag,
        floor = "Qavat" + Tag,
        apartment = "Xonadon" + Tag,
        landmark = "Moljal" + Tag,
        note = "Eslatma" + Tag,
    };

    /// <summary>Opens the cook's Mini App from Telegram; the token's client and the person's <c>users.id</c>.</summary>
    public async Task<(HttpClient Client, long UserId)> SignInAsync(ApiPostgresFixture fixture, SeededCook cook)
    {
        using var anonymous = fixture.CreateClient();
        using var response = await anonymous.PostAsJsonAsync("/api/auth/miniapp", new
        {
            botId = cook.BotId,
            initData = MiniAppLoginTests.SignedInitData(cook.BotToken, TelegramId, firstName: Name, username: Username),
        }, Ct);
        var session = await CustomerApi.ReadAsync<MiniAppLoginResponse>(fixture.Services, response);
        return (fixture.CreateClient(session.Token), session.UserId);
    }

    /// <summary>The first entry: signs in, shares the phone with the cook's bot, gets (or takes over) the profile.</summary>
    public async Task<(HttpClient Client, long UserId, long ProfileId)> EnterAsync(ApiPostgresFixture fixture, SeededCook cook)
    {
        var (client, userId) = await SignInAsync(fixture, cook);
        await SharePhoneAsync(fixture, cook, client);
        using var created = await client.PostAsJsonAsync("/api/customer/profile", new { }, Ct);
        var profile = await CustomerApi.ReadAsync<CustomerProfileResponse>(fixture.Services, created);
        return (client, userId, profile.Id);
    }

    public async Task SharePhoneAsync(ApiPostgresFixture fixture, SeededCook cook, HttpClient client)
    {
        await OkAsync(client.PostAsync("/api/customer/phone", null, Ct));
        await OkAsync(ContactAsync(fixture, cook));
    }

    /// <summary>The person's own contact reaches the cook's bot.</summary>
    public async Task<HttpResponseMessage> ContactAsync(ApiPostgresFixture fixture, SeededCook cook)
    {
        using var telegram = fixture.CreateClient();
        return await TelegramUpdates.PostAsync(
            telegram, cook.BotId, cook.WebhookSecret, TelegramUpdates.Contact(TelegramUpdates.User(TelegramId, Name), TelegramId, Phone[1..]), Ct);
    }

    /// <summary>The Mini App may write to them, reminders are on, and the bot was sent a location.</summary>
    public async Task UseTheBotAsync(ApiPostgresFixture fixture, SeededCook cook, HttpClient client)
    {
        await OkAsync(client.PostAsJsonAsync("/api/customer/write-access", new { }, Ct));
        await OkAsync(client.PatchAsJsonAsync("/api/customer/profile", new { remindersEnabled = true }, Ct));
        await OkAsync(client.PostAsJsonAsync("/api/customer/location-request", new { }, Ct));
        using var telegram = fixture.CreateClient();
        await OkAsync(TelegramUpdates.PostAsync(
            telegram, cook.BotId, cook.WebhookSecret, TelegramUpdates.Location(TelegramUpdates.User(TelegramId, Name), Lat, Lng), Ct));
    }

    /// <summary>An order of today's menu to a new address of the person's own, with a comment; the order's id.</summary>
    public async Task<long> OrderHomeAsync(IServiceProvider services, CustomerWorld world, HttpClient client, string payment = "cash")
    {
        using var saved = await client.PostAsJsonAsync("/api/customer/addresses", Address(), Ct);
        var address = await CustomerApi.ReadAsync<CustomerAddressResponse>(services, saved);
        using var placed = await CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBodyTo(
            address.Id, null, paymentMethod: payment, comment: "Izoh" + Tag, lines: [(world.PlovItemId, 2)]));
        return (await CustomerApi.ReadAsync<CustomerPlacedOrderResponse>(services, placed)).Order.Id;
    }

    /// <summary>
    /// The cook adds the person by phone with an address, takes yesterday's order from them on the phone and their money
    /// with a note, and the order is delivered.
    /// </summary>
    public async Task<(long ProfileId, long OrderId, long MenuId)> OrderByPhoneYesterdayAsync(IServiceProvider services, CustomerWorld world, HttpClient cook)
    {
        using var added = await cook.PostAsJsonAsync("/api/cook/customers", new { name = TypedName, phone = Phone }, Ct);
        var profile = await CustomerApi.ReadAsync<CookCustomerResponse>(services, added);
        using var saved = await cook.PostAsJsonAsync($"/api/cook/customers/{profile.Id}/addresses", Address("Ish"), Ct);
        await OkAsync(saved);

        var (menuId, itemId) = await YesterdaysMenuAsync(services, world);
        using var placed = await cook.PostAsJsonAsync($"/api/cook/menus/{menuId}/orders", new
        {
            clientRequestId = Guid.NewGuid(),
            cookCustomerId = profile.Id,
            items = new[] { new { menuItemId = itemId, qty = 1 } },
            paymentMethod = "cash",
            comment = "Izoh" + Tag,
        }, Ct);
        var order = (await CustomerApi.ReadAsync<PlacedOrderResponse>(services, placed)).Order;
        await PayAsync(cook, profile.Id, order.Total);
        await DeliverAsync(services, menuId);
        return (profile.Id, order.Id, menuId);
    }

    /// <summary>The cook records the person's cash with a note about them.</summary>
    public Task PayAsync(HttpClient cook, long profileId, long amount) => OkAsync(cook.PostAsJsonAsync(
        $"/api/cook/customers/{profileId}/payments", new { clientRequestId = Guid.NewGuid(), amount, method = "cash", note = "Qaytim" + Tag }, Ct));

    /// <summary>A courier takes the closed menu's order there, and with <paramref name="cash"/> its money, which the cook confirms.</summary>
    public static async Task DeliverByCourierAsync(ApiPostgresFixture fixture, CustomerWorld world, HttpClient cook, long orderId, long? cash = null)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<CookTenant>().SetCook(world.Cook.CookId);
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        var address = await db.Orders.Where(order => order.Id == orderId).Select(order => order.AddressId!.Value).SingleAsync(Ct);
        using var courier = await CourierAsync(fixture, world, world.MenuId, address);
        await OkAsync(courier.PostAsJsonAsync("/api/courier/depart", new { }, Ct));
        if (cash is long amount)
        {
            await OkAsync(courier.PostAsJsonAsync("/api/courier/cash", new { orderId, amount, clientRequestId = Guid.NewGuid() }, Ct));
            var paymentId = await db.Payments.Where(payment => payment.OrderId == orderId).Select(payment => payment.Id).SingleAsync(Ct);
            await OkAsync(cook.PostAsJsonAsync($"/api/cook/courier-payments/{paymentId}/confirm", new { }, Ct));
        }

        await OkAsync(courier.PostAsJsonAsync("/api/courier/deliver", new { orderIds = new[] { orderId } }, Ct));
    }

    /// <summary>The page of a courier who has a closed menu's orders for one address.</summary>
    public static async Task<HttpClient> CourierAsync(ApiPostgresFixture fixture, CustomerWorld world, long menuId, long addressId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<CookTenant>().SetCook(world.Cook.CookId);
        var link = await scope.ServiceProvider.GetRequiredService<CourierLinks>().CreateAsync(menuId, [addressId], "Jasur", world.Cook.OwnerUserId, Ct);
        Assert.Null(link.Error);
        return CourierWorld.Client(fixture, link.Link!.Token);
    }

    /// <summary>The menu's orders are delivered, as the courier's list leaves them.</summary>
    public static Task DeliverAsync(IServiceProvider services, long menuId) => WithDbAsync(services, async db =>
    {
        await db.Orders.IgnoreQueryFilters([TenantFilter.Name]).Where(order => order.MenuId == menuId && order.Status != OrderStatus.Cancelled)
            .ExecuteUpdateAsync(set => set.SetProperty(order => order.Status, OrderStatus.Delivered).SetProperty(order => order.DeliveredAt, DateTimeOffset.UtcNow), Ct);
        return await db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name]).Where(menu => menu.Id == menuId)
            .ExecuteUpdateAsync(set => set.SetProperty(menu => menu.Status, MenuStatus.Delivered), Ct);
    });

    /// <summary>A closed menu of yesterday with the world's plov: the cook may still add a phone order to it.</summary>
    public static Task<(long MenuId, long ItemId)> YesterdaysMenuAsync(IServiceProvider services, CustomerWorld world) => WithDbAsync(services, async db =>
    {
        var menu = new DailyMenu
        {
            CookId = world.Cook.CookId,
            Date = TashkentTime.Today(DateTimeOffset.UtcNow).AddDays(-1),
            DeadlineAt = DateTimeOffset.UtcNow.AddDays(-1),
            Status = MenuStatus.Closed,
        };
        db.DailyMenus.Add(menu);
        await db.SaveChangesAsync(Ct);
        var item = new DailyMenuItem { CookId = world.Cook.CookId, MenuId = menu.Id, DishId = world.PlovDishId, Price = 30_000 };
        db.DailyMenuItems.Add(item);
        await db.SaveChangesAsync(Ct);
        return (menu.Id, item.Id);
    });

    public static async Task OkAsync(Task<HttpResponseMessage> request)
    {
        using var response = await request;
        await OkAsync(response);
    }

    public static async Task OkAsync(HttpResponseMessage response) =>
        Assert.True(response.IsSuccessStatusCode, $"{response.RequestMessage?.RequestUri}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");

    /// <summary>Nine decimals: a point nobody else's row has.</summary>
    private static double Point(double from) => Math.Round(from + (Random.Shared.NextDouble() / 10), 9);
}
