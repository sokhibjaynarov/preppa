using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Customers;
using Oshpazim.Domain.Menus;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Tests.Customers;

/// <summary>
/// "Barcha taomlar" (<c>GET /api/customer/dishes</c>): the cook's catalog, read-only. Archived dishes and another cook's
/// dishes never show; the cook's own settings (default portion limit, archived flag) are not sent.
/// </summary>
public sealed class CustomerDishesTests(ApiPostgresFixture fixture)
{
    private const string Url = "/api/customer/dishes";

    private static CancellationToken Ct => CustomerApi.Ct;

    private IServiceProvider Services => fixture.Services;

    [Fact]
    public async Task Dishes_TheCooksActiveDishes_ByCategoryThenName_WithoutCookSettings()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        await AddDishAsync(world, "Arxivdagi sho'rva", DishCategory.FirstCourse, archived: true);
        var soup = await AddDishAsync(world, "Mastava", DishCategory.FirstCourse, description: "guruchli sho'rva", photoKey: "dishes/mastava.webp", defaultLimit: 7);
        var manti = await AddDishAsync(world, "Manti", DishCategory.SecondCourse);
        var customer = await CustomerApi.CustomerAsync(Services, world, withProfile: false);
        using var client = fixture.CreateClient(customer.Token);

        using var response = await client.GetAsync(Url, Ct);
        var json = await response.Content.ReadAsStringAsync(Ct);
        var dishes = await CustomerApi.ReadAsync<List<CustomerDishResponse>>(Services, response);

        Assert.Equal(
            [(soup, DishCategory.FirstCourse), (manti, DishCategory.SecondCourse), (world.PlovDishId, DishCategory.SecondCourse), (world.SaladDishId, DishCategory.Salad)],
            dishes.Select(dish => (dish.Id, dish.Category)));
        var mastava = dishes[0];
        Assert.Equal(("Mastava", "guruchli sho'rva", 18_000L), (mastava.Name, mastava.Description, mastava.Price));
        Assert.EndsWith("/dishes/mastava.webp", mastava.PhotoUrl);
        Assert.Null(dishes.Single(dish => dish.Id == world.SaladDishId).PhotoUrl);
        Assert.DoesNotContain("Arxivdagi", json);
        Assert.DoesNotContain("defaultLimit", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("archived", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Dishes_AnotherCooksCatalog_IsNeverListed()
    {
        var mine = await CustomerApi.SeedWorldAsync(Services);
        var theirs = await CustomerApi.SeedWorldAsync(Services);
        var secret = await AddDishAsync(theirs, "Begona taom", DishCategory.Other);
        var customer = await CustomerApi.CustomerAsync(Services, mine);
        using var client = fixture.CreateClient(customer.Token);

        var dishes = await CustomerApi.GetAsync<List<CustomerDishResponse>>(Services, client, Url);

        Assert.Equal([mine.PlovDishId, mine.SaladDishId], dishes.Select(dish => dish.Id));
        Assert.DoesNotContain(dishes, dish => dish.Id == secret || dish.Id == theirs.PlovDishId);
    }

    private async Task<long> AddDishAsync(
        CustomerWorld world, string name, DishCategory category, string? description = null, string? photoKey = null, int? defaultLimit = null, bool archived = false)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        var dish = new Dish
        {
            CookId = world.Cook.CookId, Name = name, Description = description, Category = category, Price = 18_000, PhotoKey = photoKey,
            DefaultLimit = defaultLimit, Archived = archived,
        };
        db.Dishes.Add(dish);
        await db.SaveChangesAsync(Ct);
        return dish.Id;
    }
}
