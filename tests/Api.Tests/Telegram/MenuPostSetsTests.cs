using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Telegram.MenuPosts;
using Oshpazim.Api.Tests.Customers;
using Oshpazim.Domain.Bonuses;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Tests.Telegram;

/// <summary>
/// Step 17 menu post (SPEC "Setlar" → "Menyu posti"): <c>mixed</c> has "Setlar:" with a "↳" composition line under each
/// set, then "Alohida taomlar:" with listed dishes only; <c>sets</c> shows the sets alone; "(qoldi N)" and "— tugadi" follow
/// the shared pool; over the length limit the bonus lines go first, then the "↳" lines, then the last lines; the collage
/// takes the set photo (else its first photographed dish), then the dishes, no repeats, at most four.
/// </summary>
public sealed class MenuPostSetsTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Mixed_SetsSectionWithComposition_ThenListedDishesOnly()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: 5);
        await SetWorld.AddLunchSetAsync(Services, world, breadLimit: 6);

        var post = await RenderAsync(world);

        Assert.Contains(
            "Setlar:\n• Tushlik set — 36 000 so'm (qoldi 3)\n↳ Plov, Non × 2\n\nAlohida taomlar:\n• Plov — 30 000 so'm (qoldi 5)\n• Salat — 12 000 so'm",
            post.Text);
        Assert.DoesNotContain("• Non", post.Text); // the hidden component row is not for sale alone
    }

    [Fact]
    public async Task Sets_OnlyTheSets_NoHeaders()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: 2);
        await SetWorld.AddLunchSetAsync(Services, world, MenuSellMode.Sets);

        var post = await RenderAsync(world);

        Assert.Contains("menyusi\n\n• Tushlik set — 36 000 so'm (qoldi 2)\n↳ Plov, Non × 2\n\nBuyurtma:", post.Text);
        Assert.DoesNotContain("Setlar:", post.Text);
        Assert.DoesNotContain("Alohida taomlar", post.Text);
        Assert.DoesNotContain("Salat", post.Text);
    }

    [Fact]
    public async Task Separate_NoSectionsAsBefore()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: 5);

        var post = await RenderAsync(world);

        Assert.Contains("menyusi\n\n• Plov — 30 000 so'm (qoldi 5)\n• Salat — 12 000 so'm\n\nBuyurtma:", post.Text);
    }

    [Fact]
    public async Task SetSoldOutThroughItsDish_SaysTugadi_WithoutTheReason()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: 5);
        await SetWorld.AddLunchSetAsync(Services, world, breadLimit: 1);

        var post = await RenderAsync(world);

        Assert.Contains("• Tushlik set — 36 000 so'm — tugadi\n↳ Plov, Non × 2", post.Text);
        Assert.DoesNotContain("Non tugadi", post.Text);
    }

    [Fact]
    public async Task Russian_HeadersAndArrow()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        await SetWorld.AddLunchSetAsync(Services, world);
        await WithDbAsync(db => db.TgGroups.IgnoreQueryFilters().Where(group => group.Id == world.GroupId)
            .ExecuteUpdateAsync(set => set.SetProperty(group => group.Language, Language.Ru), Ct));

        var post = await RenderAsync(world);

        Assert.Contains("Сеты:\n• Tushlik set — 36 000 сум\n↳ Plov, Non × 2\n\nОтдельные блюда:\n• Plov — 30 000 сум\n• Salat — 12 000 сум", post.Text);
    }

    [Fact]
    public async Task OverTheLimit_BonusFirst_ThenCompositionLines_ThenLastLines()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        await SetWorld.AddLunchSetAsync(Services, world);
        await WithDbAsync(async db =>
        {
            db.BonusRules.Add(new BonusRule { CookId = world.Cook.CookId, AddressId = world.AddressId, Type = BonusType.FreeDelivery, Threshold = 10 });
            await db.SaveChangesAsync(Ct);
        });

        var full = await RenderAsync(world);
        Assert.Contains("yetkazish tekin", full.Text);

        var noBonus = await RenderAsync(world, full.Text.Length - 1);
        Assert.DoesNotContain("yetkazish tekin", noBonus.Text);
        Assert.Contains("↳ Plov, Non × 2", noBonus.Text);

        var noComposition = await RenderAsync(world, noBonus.Text.Length - 1);
        Assert.DoesNotContain("↳", noComposition.Text);
        Assert.Contains("• Salat — 12 000 so'm\n\nBuyurtma:", noComposition.Text);

        var cut = await RenderAsync(world, noComposition.Text.Length - 1);
        Assert.Contains("Setlar:\n• Tushlik set — 36 000 so'm\n\nAlohida taomlar:\n• Plov — 30 000 so'm\n…\n\nBuyurtma:", cut.Text);
        Assert.True(cut.Text.Length <= noComposition.Text.Length - 1);
        Assert.StartsWith("🍽", cut.Text);
    }

    [Fact]
    public async Task CutBetweenSections_NoDanglingHeader()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        await SetWorld.AddLunchSetAsync(Services, world);
        var full = await RenderAsync(world);
        var withoutDishes = full.Text.Replace("\n• Plov — 30 000 so'm\n• Salat — 12 000 so'm", "").Replace("↳ Plov, Non × 2\n", "");

        var cut = await RenderAsync(world, withoutDishes.Length + 2);

        Assert.Contains("• Tushlik set — 36 000 so'm\n…\n\nBuyurtma:", cut.Text);
        Assert.DoesNotContain("Alohida taomlar", cut.Text);
    }

    [Fact]
    public async Task Collage_SetPhoto_ElseFirstPhotographedComponent_ThenDishes_NoRepeats()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var sets = await SetWorld.AddLunchSetAsync(Services, world);
        await WithDbAsync(async db =>
        {
            await Dish(db, world.SaladDishId, "salad.webp");
            await Dish(db, sets.BreadDishId, "bread.webp");
            await Dish(db, world.PlovDishId, "plov.webp");
        });

        // The set has no photo: its first photographed component (Plov, then Non), then the listed dishes (Plov again: no repeat).
        Assert.Equal(["plov.webp", "salad.webp"], (await RenderAsync(world)).PhotoKeys);

        await WithDbAsync(db => db.DishSets.IgnoreQueryFilters().Where(set => set.Id == sets.SetId)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.PhotoKey, "set.webp"), Ct));
        Assert.Equal(["set.webp", "plov.webp", "salad.webp"], (await RenderAsync(world)).PhotoKeys);

        static Task<int> Dish(OshpazimDbContext db, long id, string key) =>
            db.Dishes.IgnoreQueryFilters().Where(dish => dish.Id == id).ExecuteUpdateAsync(set => set.SetProperty(dish => dish.PhotoKey, key), Ct);
    }

    [Fact]
    public async Task Collage_AtMostFour_HiddenRowsInSetsModeNotShownAlone()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var sets = await SetWorld.AddLunchSetAsync(Services, world, MenuSellMode.Sets);
        await WithDbAsync(async db =>
        {
            await db.Dishes.IgnoreQueryFilters().Where(dish => dish.Id == world.SaladDishId)
                .ExecuteUpdateAsync(set => set.SetProperty(dish => dish.PhotoKey, "salad.webp"), Ct);
            await db.Dishes.IgnoreQueryFilters().Where(dish => dish.Id == sets.BreadDishId)
                .ExecuteUpdateAsync(set => set.SetProperty(dish => dish.PhotoKey, "bread.webp"), Ct);
            for (var i = 0; i < 5; i++)
            {
                var set = new DishSet { CookId = world.Cook.CookId, Name = $"Set {i}", Price = 30_000, PhotoKey = $"set{i}.webp" };
                db.DishSets.Add(set);
                await db.SaveChangesAsync(Ct);
                var row = new DailyMenuItem { CookId = world.Cook.CookId, MenuId = world.MenuId, SetId = set.Id, Price = 30_000 };
                db.DailyMenuItems.Add(row);
                await db.SaveChangesAsync(Ct);
                db.DailyMenuSetItems.Add(new DailyMenuSetItem { CookId = world.Cook.CookId, MenuItemId = row.Id, DishId = sets.BreadDishId, Qty = 2 });
                await db.SaveChangesAsync(Ct);
            }
        });

        var post = await RenderAsync(world);

        // "Tushlik set" (no photo) shows Non; the salad is hidden in sets mode and is not in the post.
        Assert.Equal(["bread.webp", "set0.webp", "set1.webp", "set2.webp"], post.PhotoKeys);
        Assert.DoesNotContain("Salat", post.Text);
    }

    private async Task<RenderedMenuPost> RenderAsync(CustomerWorld world, int maxLength = MenuPostRenderer.MaxText)
    {
        await using var scope = Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<MenuPostRenderer>().RenderAsync(world.MenuId, world.GroupId, Ct, maxLength);
    }

    private async Task WithDbAsync(Func<OshpazimDbContext, Task> action)
    {
        await using var scope = Services.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<OshpazimDbContext>());
    }
}
