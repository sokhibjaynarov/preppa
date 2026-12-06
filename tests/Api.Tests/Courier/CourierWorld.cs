using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Customers;
using Oshpazim.Api.Tests.Customers;
using Oshpazim.Domain.Bonuses;
using Oshpazim.Infrastructure.Courier;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using static Oshpazim.Api.Tests.Deadlines.DeadlineWorld;

namespace Oshpazim.Api.Tests.Courier;

/// <summary>
/// Step 13: a closed menu with three stops and canary values a courier must never see. IT Park (shared): Dilnoza (cash,
/// comment and gift canaries), Sardor (card); Bank (shared): Kamola (cash); Bobur's own "Uy" (personal, cash). Every
/// customer has a phone of their own (<see cref="PhoneAsync"/>); the cook's card details are the fake test card.
/// </summary>
internal sealed record CourierWorld(
    CustomerWorld World,
    SeededCustomer Dilnoza,
    long DilnozaOrder,
    SeededCustomer Sardor,
    long SardorOrder,
    SeededCustomer Kamola,
    long KamolaOrder,
    SeededCustomer Bobur,
    long BoburOrder,
    long BoburHomeId)
{

    public const string Comment = "canary-comment-dilnoza";
    public const string Gift = "canary-gift-kompot";
    public const string FakeCard = "8600 0000 0000 0000";
    public const string HomeText = "canary-home-yunusobod";

    public long CookId => World.Cook.CookId;

    public long ItParkId => World.AddressId;

    public long BankId => World.OtherGroupAddressId;

    public static async Task<CourierWorld> CreateAsync(ApiPostgresFixture fixture, bool canMessage = false)
    {
        var services = fixture.Services;
        var world = await CustomerApi.SeedWorldAsync(services, plovLimit: 20);
        await RuleAsync(services, world.Cook.CookId, BonusType.Gift, 1, $$"""{"text": "{{Gift}}"}""");
        await using (var scope = services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().Cooks.IgnoreQueryFilters()
                .Where(cook => cook.Id == world.Cook.CookId)
                .ExecuteUpdateAsync(set => set.SetProperty(cook => cook.PaymentDetails, $$"""{"card_number": "{{FakeCard}}", "card_holder": "TEST"}"""), Ct);
        }

        var (dilnoza, dilnozaOrder) = await OrderAsync(fixture, world, "Dilnoza", comment: Comment, canMessage: canMessage);
        var (sardor, sardorOrder) = await OrderAsync(fixture, world, "Sardor", payment: "card", canMessage: canMessage);

        var kamola = await CustomerApi.CustomerAsync(services, world, firstName: "Kamola", canMessage: canMessage);
        long kamolaOrder;
        using (var client = fixture.CreateClient(kamola.Token))
        {
            using var placed = await CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBodyTo(world.OtherGroupAddressId, world.OtherGroupRef, lines: [(world.SaladItemId, 1)]));
            kamolaOrder = (await CustomerApi.ReadAsync<CustomerPlacedOrderResponse>(services, placed)).Order.Id;
        }

        var bobur = await CustomerApi.CustomerAsync(services, world, firstName: "Bobur", canMessage: canMessage);
        long boburOrder, homeId;
        using (var client = fixture.CreateClient(bobur.Token))
        {
            using var created = await client.PostAsJsonAsync("/api/customer/addresses", CustomerApi.AddressBody("Uy", text: HomeText), Ct);
            homeId = (await CustomerApi.ReadAsync<CustomerAddressResponse>(services, created)).Id;
            using var placed = await CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBodyTo(homeId, null, lines: [(world.PlovItemId, 2)]));
            boburOrder = (await CustomerApi.ReadAsync<CustomerPlacedOrderResponse>(services, placed)).Order.Id;
        }

        await CloseMenuAsync(services, world);
        return new CourierWorld(world, dilnoza, dilnozaOrder, sardor, sardorOrder, kamola, kamolaOrder, bobur, boburOrder, homeId);
    }

    /// <summary>A courier link of this world's menu (the cook's service, as the cook API calls it); returns its token.</summary>
    public async Task<(long LinkId, string Token)> LinkAsync(IServiceProvider services, params long[] addressIds)
    {
        await using var scope = services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<CookTenant>().SetCook(CookId);
        var links = scope.ServiceProvider.GetRequiredService<CourierLinks>();
        var result = await links.CreateAsync(World.MenuId, addressIds, "Jasur", World.Cook.OwnerUserId, Ct);
        Assert.Null(result.Error);
        return (result.Link!.Id, result.Link.Token!);
    }

    /// <summary>A customer's own phone (<c>users.phone</c>, unique per seeded customer).</summary>
    public async Task<string> PhoneAsync(IServiceProvider services, SeededCustomer customer)
    {
        await using var scope = services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().Users.IgnoreQueryFilters()
            .Where(user => user.Id == customer.UserId).Select(user => user.Phone).SingleAsync(Ct))!;
    }

    public static HttpClient Client(ApiPostgresFixture fixture, string? token)
    {
        var client = fixture.CreateClient();
        if (token is not null)
        {
            client.DefaultRequestHeaders.Add("X-Courier-Token", token);
        }

        return client;
    }

    public static JsonSerializerOptions Json(IServiceProvider services) => CustomerApi.Json(services);

    public static async Task<T> WithDbAsync<T>(IServiceProvider services, long cookId, Func<OshpazimDbContext, Task<T>> read)
    {
        await using var scope = services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<CookTenant>().SetCook(cookId);
        return await read(scope.ServiceProvider.GetRequiredService<OshpazimDbContext>());
    }
}
