using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Oshpazim.Api.Auth;
using Oshpazim.Api.Customers;
using Oshpazim.Api.Telegram;
using Oshpazim.Api.Tests.Seed;
using Oshpazim.Domain;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Api.Tests.Customers;

/// <summary>
/// One cook's world for customer tests: two groups, each with its own linked address (plus an inactive address in the
/// first group), two dishes, and today's open menu (Plov with a portion limit, Salat without one).
/// </summary>
/// <param name="GroupRef">The signed ref of <paramref name="GroupId"/>, as the group post's button carries it.</param>
/// <param name="OtherGroupAddressId">An address linked only to the other group: a customer from the first must never see it.</param>
internal sealed record CustomerWorld(
    SeededCook Cook,
    long GroupId,
    string GroupRef,
    long OtherGroupId,
    string OtherGroupRef,
    long AddressId,
    long OtherGroupAddressId,
    long InactiveAddressId,
    long MenuId,
    long PlovItemId,
    long SaladItemId,
    long PlovDishId,
    long SaladDishId,
    long SetId);

internal sealed record SeededCustomer(long UserId, long TelegramId, long? ProfileId, string Token);

/// <summary>Rows inserted with no tenant (as in <see cref="ApiSeed"/>) and HTTP helpers for <c>/api/customer</c>.</summary>
internal static class CustomerApi
{
    public const string AddressContactPhone = "+998909998877";

    public const string AddressContactName = "Kotiba Zuhra";

    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static JsonSerializerOptions Json(IServiceProvider services) =>
        services.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions;

    public static async Task<CustomerWorld> SeedWorldAsync(
        IServiceProvider services,
        int? plovLimit = 5,
        DateTimeOffset? deadline = null)
    {
        var cook = await ApiSeed.SeedCookAsync(services);
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();

        var cookBotId = await db.CookBots.IgnoreQueryFilters().Where(bot => bot.CookId == cook.CookId).Select(bot => bot.Id).SingleAsync(Ct);
        await db.Cooks.IgnoreQueryFilters().Where(row => row.Id == cook.CookId).ExecuteUpdateAsync(
            set => set.SetProperty(row => row.PaymentDetails, """{"card_number": "8600 1234 5678 9012", "card_holder": "MALIKA K"}"""),
            Ct);

        TgGroup Group(string title) => new()
        {
            CookId = cook.CookId, CookBotId = cookBotId, ChatId = -1_000_000_000_000 - ApiSeed.NextTelegramId(), Title = title,
            BotStatus = GroupBotStatus.Member, LinkedAt = DateTimeOffset.UtcNow,
        };

        Address NewAddress(string name, bool active = true) => new()
        {
            CookId = cook.CookId, Name = name, Lat = 41.3111, Lng = 69.2797, Floor = "3-qavat", AddressText = "Mirzo Ulug'bek 1",
            ContactName = AddressContactName, ContactPhone = AddressContactPhone, Active = active,
        };

        var group = Group("IT Park guruhi");
        var otherGroup = Group("Bank guruhi");
        var address = NewAddress("IT Park");
        var otherAddress = NewAddress("Bank Markaziy");
        var inactive = NewAddress("Yopilgan manzil", active: false);
        var plov = new Dish { CookId = cook.CookId, Name = "Plov", Description = "guruch, go'sht, sabzi", Category = DishCategory.SecondCourse, Price = 30_000 };
        var salad = new Dish { CookId = cook.CookId, Name = "Salat", Category = DishCategory.Salad, Price = 12_000 };
        var menu = new DailyMenu
        {
            CookId = cook.CookId,
            Date = TashkentTime.Today(DateTimeOffset.UtcNow),
            DeadlineAt = deadline ?? DateTimeOffset.UtcNow.AddHours(2),
            Status = MenuStatus.Open,
        };
        db.AddRange(group, otherGroup, address, otherAddress, inactive, plov, salad, menu);
        db.DeliveryTerms.Add(new Domain.Delivery.DeliveryTerms { CookId = cook.CookId, Mode = Domain.Delivery.DeliveryMode.Fixed, FixedFee = 5_000 });
        await db.SaveChangesAsync(Ct);

        var plovItem = new DailyMenuItem { CookId = cook.CookId, MenuId = menu.Id, DishId = plov.Id, Price = 30_000, PortionLimit = plovLimit };
        var saladItem = new DailyMenuItem { CookId = cook.CookId, MenuId = menu.Id, DishId = salad.Id, Price = 12_000 };
        db.AddRange(
            plovItem,
            saladItem,
            new GroupAddress { CookId = cook.CookId, GroupId = group.Id, AddressId = address.Id },
            new GroupAddress { CookId = cook.CookId, GroupId = group.Id, AddressId = inactive.Id },
            new GroupAddress { CookId = cook.CookId, GroupId = otherGroup.Id, AddressId = otherAddress.Id });
        await db.SaveChangesAsync(Ct);

        // Step 17: a catalog set (not on the menu): Plov + Salat for 38 000.
        var lunch = new DishSet { CookId = cook.CookId, Name = "Tushlik set", Price = 38_000 };
        db.Add(lunch);
        await db.SaveChangesAsync(Ct);
        db.AddRange(
            new DishSetItem { CookId = cook.CookId, SetId = lunch.Id, DishId = plov.Id, Qty = 1 },
            new DishSetItem { CookId = cook.CookId, SetId = lunch.Id, DishId = salad.Id, Qty = 1 });
        await db.SaveChangesAsync(Ct);

        var refs = services.GetRequiredService<GroupRefs>();
        return new CustomerWorld(
            cook, group.Id, refs.Create(group.Id), otherGroup.Id, refs.Create(otherGroup.Id), address.Id, otherAddress.Id, inactive.Id,
            menu.Id, plovItem.Id, saladItem.Id, plov.Id, salad.Id, lunch.Id);
    }

    /// <summary>A Telegram user with a Mini App token for the world's bot, with or without a profile at the cook.</summary>
    public static async Task<SeededCustomer> CustomerAsync(
        IServiceProvider services,
        CustomerWorld world,
        bool withProfile = true,
        bool withAddress = true,
        string firstName = "Dilnoza",
        bool canMessage = false,
        Language language = Language.Uz)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();

        var telegramId = ApiSeed.NextTelegramId();
        var user = new User { TelegramUserId = telegramId, FirstName = firstName, Phone = ApiSeed.NextPhone(), Language = language };
        db.Users.Add(user);
        await db.SaveChangesAsync(Ct);

        long? profileId = null;
        if (withProfile)
        {
            var profile = new CookCustomer
            {
                CookId = world.Cook.CookId, UserId = user.Id, DefaultAddressId = withAddress ? world.AddressId : null, CanMessage = canMessage,
            };
            db.CookCustomers.Add(profile);
            await db.SaveChangesAsync(Ct);
            profileId = profile.Id;
        }

        return new SeededCustomer(user.Id, telegramId, profileId, Token(services, world.Cook, user.Id, telegramId));
    }

    /// <summary>A Mini App token as the API issues it to a customer (not the cook) of <paramref name="cook"/>.</summary>
    public static string Token(IServiceProvider services, SeededCook cook, long userId, long telegramId) =>
        services.GetRequiredService<JwtIssuer>().IssueMiniApp(userId, telegramId, cook.CookId, cook.BotId, [Roles.Customer]).Token;

    /// <summary>The cook's own panel session (cook role).</summary>
    public static string CookToken(IServiceProvider services, SeededCook cook) =>
        services.GetRequiredService<JwtIssuer>().IssueMiniApp(cook.OwnerUserId, cook.OwnerTelegramId, cook.CookId, cook.BotId, [Roles.Cook]).Token;

    /// <summary>
    /// The cook's read-only "customer view" session, as the Mini App gets it: the cook's own token (cook role only)
    /// asks <c>POST /api/auth/miniapp/preview</c>.
    /// </summary>
    public static async Task<string> PreviewTokenAsync(ApiPostgresFixture fixture, SeededCook cook)
    {
        var cookToken = fixture.Services.GetRequiredService<JwtIssuer>()
            .IssueMiniApp(cook.OwnerUserId, cook.OwnerTelegramId, cook.CookId, cook.BotId, [Roles.Cook]).Token;
        using var client = fixture.CreateClient(cookToken);
        using var response = await client.PostAsJsonAsync("/api/auth/miniapp/preview", new { }, Ct);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))?["token"]?.GetValue<string>()
            ?? throw new HttpRequestException($"preview session: {(int)response.StatusCode}");
    }

    public static object OrderBody(Guid? requestId = null, string paymentMethod = "cash", string? comment = null, params (long Item, int Qty)[] lines) =>
        OrderBodyTo(addressId: null, group: null, requestId, paymentMethod, comment, lines);

    /// <summary>An order to <paramref name="addressId"/> (null: the profile's default), opened from <paramref name="group"/>.</summary>
    public static object OrderBodyTo(long? addressId, string? group, Guid? requestId = null, string paymentMethod = "cash", string? comment = null, params (long Item, int Qty)[] lines) => new
    {
        clientRequestId = requestId ?? Guid.NewGuid(),
        addressId,
        group,
        items = lines.Select(line => new { menuItemId = line.Item, qty = line.Qty }).ToArray(),
        paymentMethod,
        comment,
    };

    /// <summary>A personal address body with a point (the Mini App's form).</summary>
    public static object AddressBody(string name = "Uy", Guid? requestId = null, double? lat = 41.2995, double? lng = 69.2401, string? text = "Chilonzor 9") => new
    {
        clientRequestId = requestId ?? Guid.NewGuid(),
        name,
        lat,
        lng,
        addressText = text,
        entrance = "2",
        floor = "4",
        apartment = "12",
        landmark = "Korzinka yonida",
        note = "Domofon 12",
    };

    public static async Task<CustomerAddressResponse> AddAddressAsync(IServiceProvider services, HttpClient client, string name = "Uy")
    {
        using var response = await client.PostAsJsonAsync("/api/customer/addresses", AddressBody(name), Ct);
        return await ReadAsync<CustomerAddressResponse>(services, response);
    }

    public static Task<HttpResponseMessage> PlaceAsync(HttpClient client, long menuId, object body) =>
        client.PostAsJsonAsync($"/api/customer/menus/{menuId}/orders", body, Ct);

    public static async Task<T> ReadAsync<T>(IServiceProvider services, HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        }

        return (await response.Content.ReadFromJsonAsync<T>(Json(services), Ct))!;
    }

    public static async Task<T> GetAsync<T>(IServiceProvider services, HttpClient client, string path)
    {
        using var response = await client.GetAsync(path, Ct);
        return await ReadAsync<T>(services, response);
    }

    public static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))?["code"]?.GetValue<string>();

    public static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == status, $"expected {(int)status} {code}, got {(int)response.StatusCode}: {body}");
        Assert.Equal(code, JsonNode.Parse(body)?["code"]?.GetValue<string>());
    }

    /// <summary>
    /// 19-qadam: changes the cook's delivery terms (the world starts with a fixed 5 000 so'm fee for every address), as a
    /// platform write with no tenant.
    /// </summary>
    public static async Task SetTermsAsync(IServiceProvider services, long cookId, Action<Domain.Delivery.DeliveryTerms> change)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        var terms = await db.DeliveryTerms.IgnoreQueryFilters([TenantFilter.Name]).SingleOrDefaultAsync(row => row.CookId == cookId, Ct);
        if (terms is null)
        {
            terms = new Domain.Delivery.DeliveryTerms { CookId = cookId };
            db.DeliveryTerms.Add(terms);
        }

        change(terms);
        await db.SaveChangesAsync(Ct);
    }

    /// <summary>Platform-level read (no tenant) of a menu item's sold portions.</summary>
    public static async Task<int> SoldAsync(IServiceProvider services, long menuItemId)
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().DailyMenuItems
            .IgnoreQueryFilters([TenantFilter.Name]).Where(item => item.Id == menuItemId).Select(item => item.SoldCount).SingleAsync(Ct);
    }
}
