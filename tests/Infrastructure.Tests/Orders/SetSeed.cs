using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Menus;

namespace Oshpazim.Infrastructure.Tests.Orders;

/// <param name="LunchRowId">"Tushlik set" (Plov × 1 + Non × 2, 36 000).</param>
/// <param name="BigRowId">"Katta set" (Plov × 2 + Salat × 1, 65 000).</param>
/// <param name="BreadRowId">Non's hidden row (4 000).</param>
internal sealed record SetRows(long LunchRowId, long BigRowId, long BreadRowId);

/// <summary>
/// Step 17 over <see cref="OrderSeed"/>: the open menu becomes <paramref name="mode"/> with two set rows sharing the plov
/// pool. In <c>sets</c> the plov and salad rows turn hidden (<c>listed = false</c>), as the menu API writes them.
/// </summary>
internal static class SetSeed
{
    public const long Lunch = 36_000;
    public const long Big = 65_000;

    public static async Task<SetRows> AddAsync(
        PostgresFixture fixture, OrderSeed seed, MenuSellMode mode, CancellationToken ct, int? breadLimit = null, int? lunchLimit = null)
    {
        await using var db = fixture.CreateContext(cookId: null);
        var cookId = seed.CookId;
        var plov = await db.DailyMenuItems.IgnoreQueryFilters().Where(item => item.Id == seed.PlovItemId).Select(item => item.DishId!.Value).SingleAsync(ct);
        var salad = await db.DailyMenuItems.IgnoreQueryFilters().Where(item => item.Id == seed.SaladItemId).Select(item => item.DishId!.Value).SingleAsync(ct);
        var bread = new Dish { CookId = cookId, Name = "Non", Category = DishCategory.Other, Price = 4_000 };
        var lunch = new DishSet { CookId = cookId, Name = "Tushlik set", Price = Lunch };
        var big = new DishSet { CookId = cookId, Name = "Katta set", Price = Big };
        db.AddRange(bread, lunch, big);
        await db.SaveChangesAsync(ct);

        var breadRow = new DailyMenuItem { CookId = cookId, MenuId = seed.MenuId, DishId = bread.Id, Price = 4_000, PortionLimit = breadLimit, Listed = false };
        var lunchRow = new DailyMenuItem { CookId = cookId, MenuId = seed.MenuId, SetId = lunch.Id, Price = Lunch, PortionLimit = lunchLimit };
        var bigRow = new DailyMenuItem { CookId = cookId, MenuId = seed.MenuId, SetId = big.Id, Price = Big };
        db.AddRange(breadRow, lunchRow, bigRow);
        await db.SaveChangesAsync(ct);
        db.AddRange(
            new DailyMenuSetItem { CookId = cookId, MenuItemId = lunchRow.Id, DishId = plov, Qty = 1 },
            new DailyMenuSetItem { CookId = cookId, MenuItemId = lunchRow.Id, DishId = bread.Id, Qty = 2 },
            new DailyMenuSetItem { CookId = cookId, MenuItemId = bigRow.Id, DishId = plov, Qty = 2 },
            new DailyMenuSetItem { CookId = cookId, MenuItemId = bigRow.Id, DishId = salad, Qty = 1 });
        await db.SaveChangesAsync(ct);

        await db.DailyMenus.IgnoreQueryFilters().Where(menu => menu.Id == seed.MenuId).ExecuteUpdateAsync(set => set.SetProperty(menu => menu.SellMode, mode), ct);
        if (mode == MenuSellMode.Sets)
        {
            await db.DailyMenuItems.IgnoreQueryFilters().Where(item => item.Id == seed.PlovItemId || item.Id == seed.SaladItemId)
                .ExecuteUpdateAsync(set => set.SetProperty(item => item.Listed, false), ct);
        }

        return new SetRows(lunchRow.Id, bigRow.Id, breadRow.Id);
    }
}
