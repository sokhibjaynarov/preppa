using Microsoft.EntityFrameworkCore;
using Npgsql;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Menus;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Infrastructure.Tests.Tenancy;

/// <summary>A cook-scoped context can only write its own cook's rows.</summary>
public sealed class TenantWriteGuardTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Add_WithOtherCooksId_Throws_AndSavesNothing()
    {
        var a = await CookGraph.SeedAsync(fixture, Ct);
        var b = await CookGraph.SeedAsync(fixture, Ct);
        var name = $"Somsa {CookGraph.NewToken()}";

        await using (var db = fixture.CreateContext(a.CookId))
        {
            db.Dishes.Add(NewDish(b.CookId, name));
            await Assert.ThrowsAsync<CrossTenantWriteException>(() => db.SaveChangesAsync(Ct));
        }

        await using var check = fixture.CreateContext(cookId: null);
        Assert.False(await check.Dishes.IgnoreQueryFilters().AnyAsync(dish => dish.Name == name, Ct));
    }

    [Fact]
    public async Task Add_WithoutCookId_IsStampedWithCurrentCook()
    {
        var a = await CookGraph.SeedAsync(fixture, Ct);
        var dish = NewDish(cookId: 0, $"Manti {CookGraph.NewToken()}");

        await using (var db = fixture.CreateContext(a.CookId))
        {
            db.Dishes.Add(dish);
            await db.SaveChangesAsync(Ct);
        }

        await using var check = fixture.CreateContext(cookId: null);
        var saved = await check.Dishes.IgnoreQueryFilters().SingleAsync(d => d.Id == dish.Id, Ct);
        Assert.Equal(a.CookId, saved.CookId);
    }

    [Fact]
    public async Task UpdateByAttachingOtherCooksRowId_FailsAndLeavesRowUnchanged()
    {
        var a = await CookGraph.SeedAsync(fixture, Ct);
        var b = await CookGraph.SeedAsync(fixture, Ct);

        await using (var db = fixture.CreateContext(a.CookId))
        {
            // The classic "update by id from the request body" bug: B's id, A's cook_id.
            var forged = NewDish(a.CookId, "Hacked");
            forged.Id = b.DishId;
            db.Dishes.Update(forged);

            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => db.SaveChangesAsync(Ct));
        }

        await using var check = fixture.CreateContext(cookId: null);
        var dish = await check.Dishes.IgnoreQueryFilters().SingleAsync(d => d.Id == b.DishId, Ct);
        Assert.Equal("Osh", dish.Name);
        Assert.Equal(b.CookId, dish.CookId);
    }

    [Fact]
    public async Task ModifyingOtherCook_Throws()
    {
        var a = await CookGraph.SeedAsync(fixture, Ct);
        var b = await CookGraph.SeedAsync(fixture, Ct);

        await using var db = fixture.CreateContext(a.CookId);
        db.Cooks.Update(new Cook { Id = b.CookId, OwnerUserId = b.OwnerUserId, DisplayName = "Hacked" });

        await Assert.ThrowsAsync<CrossTenantWriteException>(() => db.SaveChangesAsync(Ct));
    }

    [Fact]
    public async Task ModifyingSharedTemplate_InCookContext_Throws()
    {
        var a = await CookGraph.SeedAsync(fixture, Ct);
        long templateId;
        await using (var setup = fixture.CreateContext(cookId: null))
        {
            var shared = new Domain.Platform.MessageTemplate
            {
                Key = $"shared_{CookGraph.NewToken()}",
                Lang = Domain.Users.Language.Uz,
                Text = "Salom",
            };
            setup.MessageTemplates.Add(shared);
            await setup.SaveChangesAsync(Ct);
            templateId = shared.Id;
        }

        await using var db = fixture.CreateContext(a.CookId);
        var template = await db.MessageTemplates.SingleAsync(t => t.Id == templateId, Ct);
        template.Text = "A's text for everyone";

        await Assert.ThrowsAsync<CrossTenantWriteException>(() => db.SaveChangesAsync(Ct));
    }

    [Fact]
    public async Task ReferenceToOtherCooksRow_IsRejectedByDatabase()
    {
        var a = await CookGraph.SeedAsync(fixture, Ct);
        var b = await CookGraph.SeedAsync(fixture, Ct);

        // No tenant, so only the database can stop A's menu from selling B's dish.
        await using var db = fixture.CreateContext(cookId: null);
        db.DailyMenuItems.Add(new DailyMenuItem
        {
            CookId = a.CookId,
            MenuId = a.MenuId,
            DishId = b.DishId,
            Price = 30_000,
        });

        await DbAssert.ViolatesAsync(
            PostgresErrorCodes.ForeignKeyViolation,
            () => db.SaveChangesAsync(Ct),
            "fk_daily_menu_items_dishes_dish_id_cook_id");
    }

    private static Dish NewDish(long cookId, string name) =>
        new() { CookId = cookId, Name = name, Category = DishCategory.Salad, Price = 15_000 };
}
