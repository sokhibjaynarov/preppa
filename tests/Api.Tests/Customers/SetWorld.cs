using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Domain.Menus;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Tests.Customers;

/// <param name="SetRowId">The menu row of "Tushlik set" (Plov + 2 Non).</param>
/// <param name="BreadRowId">Non's hidden portion row.</param>
internal sealed record SetMenu(long SetId, long SetRowId, long BreadDishId, long BreadRowId);

/// <summary>
/// Step 17 over <see cref="CustomerApi.SeedWorldAsync"/>: the world's open menu becomes <paramref name="mode"/> and gets
/// "Tushlik set" (Plov × 1 + Non × 2, 36 000) with its composition copy and a hidden Non row. In <c>sets</c> the world's
/// Plov and Salat rows turn hidden; Plov is the set's palov pool either way.
/// </summary>
internal static class SetWorld
{
    public const long SetPrice = 36_000;

    public static async Task<SetMenu> AddLunchSetAsync(
        IServiceProvider services, CustomerWorld world, MenuSellMode mode = MenuSellMode.Mixed, int? setLimit = null, int? breadLimit = null)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        var cookId = world.Cook.CookId;

        var bread = new Dish { CookId = cookId, Name = "Non", Category = DishCategory.Other, Price = 4_000 };
        var set = new DishSet { CookId = cookId, Name = "Tushlik set", Price = SetPrice };
        db.AddRange(bread, set);
        await db.SaveChangesAsync(ct);
        db.AddRange(
            new DishSetItem { CookId = cookId, SetId = set.Id, DishId = world.PlovDishId, Qty = 1 },
            new DishSetItem { CookId = cookId, SetId = set.Id, DishId = bread.Id, Qty = 2 });
        var setRow = new DailyMenuItem { CookId = cookId, MenuId = world.MenuId, SetId = set.Id, Price = SetPrice, PortionLimit = setLimit };
        var breadRow = new DailyMenuItem { CookId = cookId, MenuId = world.MenuId, DishId = bread.Id, Price = 4_000, PortionLimit = breadLimit, Listed = false };
        db.AddRange(setRow, breadRow);
        await db.SaveChangesAsync(ct);
        db.AddRange(
            new DailyMenuSetItem { CookId = cookId, MenuItemId = setRow.Id, DishId = world.PlovDishId, Qty = 1 },
            new DailyMenuSetItem { CookId = cookId, MenuItemId = setRow.Id, DishId = bread.Id, Qty = 2 });
        await db.SaveChangesAsync(ct);

        await db.DailyMenus.IgnoreQueryFilters().Where(menu => menu.Id == world.MenuId)
            .ExecuteUpdateAsync(update => update.SetProperty(menu => menu.SellMode, mode), ct);
        if (mode == MenuSellMode.Sets)
        {
            await db.DailyMenuItems.IgnoreQueryFilters().Where(item => item.Id == world.PlovItemId || item.Id == world.SaladItemId)
                .ExecuteUpdateAsync(update => update.SetProperty(item => item.Listed, false), ct);
        }

        return new SetMenu(set.Id, setRow.Id, bread.Id, breadRow.Id);
    }
}
