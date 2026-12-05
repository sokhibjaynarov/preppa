using Microsoft.EntityFrameworkCore;
using Npgsql;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Platform;
using Oshpazim.Domain.Users;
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
            var shared = new MessageTemplate
            {
                Key = $"shared_{CookGraph.NewToken()}",
                Lang = Language.Uz,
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

    [Fact]
    public async Task UpdateByAttachingSharedTemplateId_FailsAndLeavesTemplateUnchanged()
    {
        var a = await CookGraph.SeedAsync(fixture, Ct);
        var key = $"shared_{CookGraph.NewToken()}";
        var shared = new MessageTemplate { Key = key, Lang = Language.Uz, Text = "Salom" };
        await using (var setup = fixture.CreateContext(cookId: null))
        {
            setup.MessageTemplates.Add(shared);
            await setup.SaveChangesAsync(Ct);
        }

        await using (var db = fixture.CreateContext(a.CookId))
        {
            // Forged: the shared template's id with A's cook_id, so the guard sees "A's own row".
            db.MessageTemplates.Update(new MessageTemplate
            {
                Id = shared.Id,
                CookId = a.CookId,
                Key = key,
                Lang = Language.Uz,
                Text = "A's text for everyone",
            });

            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => db.SaveChangesAsync(Ct));
        }

        await using var check = fixture.CreateContext(cookId: null);
        var saved = await check.MessageTemplates.IgnoreQueryFilters().SingleAsync(t => t.Id == shared.Id, Ct);
        Assert.Null(saved.CookId);
        Assert.Equal("Salom", saved.Text);
    }

    [Fact]
    public async Task UpdateByAttachingOtherCooksBotErrorId_FailsAndLeavesRowUnchanged()
    {
        var a = await CookGraph.SeedAsync(fixture, Ct);
        var b = await CookGraph.SeedAsync(fixture, Ct);
        var bError = b.Rows.Single(row => row.Entity == typeof(BotError));

        await using (var db = fixture.CreateContext(a.CookId))
        {
            db.BotErrors.Update(new BotError { Id = bError.Id, CookId = a.CookId, BotId = 1, Method = "forged" });

            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => db.SaveChangesAsync(Ct));
        }

        await using var check = fixture.CreateContext(cookId: null);
        var saved = await check.BotErrors.IgnoreQueryFilters().SingleAsync(e => e.Id == bError.Id, Ct);
        Assert.Equal(b.CookId, saved.CookId);
        Assert.Equal("sendMessage", saved.Method);
    }

    [Fact]
    public async Task UpdateByAttachingInvisibleUserId_Throws_AndLeavesUserUnchanged()
    {
        var a = await CookGraph.SeedAsync(fixture, Ct);
        var b = await CookGraph.SeedAsync(fixture, Ct);

        await using (var db = fixture.CreateContext(a.CookId))
        {
            // B's customer is not visible to A, so A must not be able to overwrite it either.
            db.Users.Update(new User { Id = b.CustomerUserId, TelegramUserId = CookGraph.NextTelegramId(), FirstName = "Hacked" });

            await Assert.ThrowsAsync<CrossTenantWriteException>(() => db.SaveChangesAsync(Ct));
        }

        await using var check = fixture.CreateContext(cookId: null);
        var saved = await check.Users.IgnoreQueryFilters().SingleAsync(u => u.Id == b.CustomerUserId, Ct);
        Assert.Equal("Aziz", saved.FirstName);
    }

    [Fact]
    public async Task UpdatingOwnCustomerUser_Succeeds()
    {
        var a = await CookGraph.SeedAsync(fixture, Ct);

        await using (var db = fixture.CreateContext(a.CookId))
        {
            var customer = await db.Users.SingleAsync(u => u.Id == a.CustomerUserId, Ct);
            customer.Phone = "+998901234567";
            await db.SaveChangesAsync(Ct);
        }

        await using var check = fixture.CreateContext(cookId: null);
        var saved = await check.Users.IgnoreQueryFilters().SingleAsync(u => u.Id == a.CustomerUserId, Ct);
        Assert.Equal("+998901234567", saved.Phone);
    }

    [Fact]
    public async Task CustomerSession_CreatesItsOwnFirstProfile_AndUpdatesItsUser()
    {
        var a = await CookGraph.SeedAsync(fixture, Ct);
        var b = await CookGraph.SeedAsync(fixture, Ct);

        await using (var db = fixture.CreateCustomerContext(a.CookId, b.CustomerUserId))
        {
            // First visit to A's Mini App by B's customer: the login flow loaded the user without the filter.
            var user = await db.Users.IgnoreQueryFilters([TenantFilter.Name]).SingleAsync(u => u.Id == b.CustomerUserId, Ct);
            user.Phone = "+998907654321";
            db.CookCustomers.Add(new CookCustomer { UserId = user.Id });
            await db.SaveChangesAsync(Ct);
        }

        await using var check = fixture.CreateContext(a.CookId);
        var visible = await check.Users.SingleAsync(u => u.Id == b.CustomerUserId, Ct);
        Assert.Equal("+998907654321", visible.Phone);
    }

    [Fact]
    public async Task ChangingProfileUserId_InCookContext_Throws_AndNothingLeaks()
    {
        var a = await CookGraph.SeedAsync(fixture, Ct);
        var b = await CookGraph.SeedAsync(fixture, Ct);

        await using (var db = fixture.CreateContext(a.CookId))
        {
            var profile = await db.CookCustomers.SingleAsync(c => c.Id == a.CookCustomerId, Ct);
            profile.UserId = b.CustomerUserId;

            await Assert.ThrowsAsync<CrossTenantWriteException>(() => db.SaveChangesAsync(Ct));
        }

        await using var check = fixture.CreateContext(a.CookId);
        Assert.Null(await check.Users.SingleOrDefaultAsync(u => u.Id == b.CustomerUserId, Ct));
        var unchanged = await check.CookCustomers.SingleAsync(c => c.Id == a.CookCustomerId, Ct);
        Assert.Equal(a.CustomerUserId, unchanged.UserId);
    }

    [Fact]
    public async Task AddingProfileForExistingUser_InCookContext_Throws()
    {
        var a = await CookGraph.SeedAsync(fixture, Ct);
        var b = await CookGraph.SeedAsync(fixture, Ct);

        await using (var db = fixture.CreateContext(a.CookId))
        {
            db.CookCustomers.Add(new CookCustomer { UserId = b.CustomerUserId });

            await Assert.ThrowsAsync<CrossTenantWriteException>(() => db.SaveChangesAsync(Ct));
        }

        await using var check = fixture.CreateContext(a.CookId);
        Assert.Null(await check.Users.SingleOrDefaultAsync(u => u.Id == b.CustomerUserId, Ct));
    }

    [Fact]
    public async Task AddingPhoneCustomer_InCookContext_CreatesUserVisibleOnlyToThatCook()
    {
        var a = await CookGraph.SeedAsync(fixture, Ct);
        var b = await CookGraph.SeedAsync(fixture, Ct);
        var phoneCustomer = new User { TelegramUserId = null, FirstName = "Bahrom aka", Phone = "+998901234500" };

        await using (var db = fixture.CreateContext(a.CookId))
        {
            db.CookCustomers.Add(new CookCustomer { User = phoneCustomer, DefaultAddressId = a.AddressId });
            await db.SaveChangesAsync(Ct);
        }

        await using var asA = fixture.CreateContext(a.CookId);
        await using var asB = fixture.CreateContext(b.CookId);
        Assert.NotNull(await asA.Users.SingleOrDefaultAsync(u => u.Id == phoneCustomer.Id, Ct));
        Assert.Null(await asB.Users.SingleOrDefaultAsync(u => u.Id == phoneCustomer.Id, Ct));
    }

    [Fact]
    public async Task AddingUserWithTelegramId_InCookContext_Throws()
    {
        var a = await CookGraph.SeedAsync(fixture, Ct);

        // Only the Telegram login (platform code) creates users with a Telegram id; a cook adds phone customers.
        await using var db = fixture.CreateContext(a.CookId);
        db.CookCustomers.Add(new CookCustomer { User = CookGraph.NewUser("Soxta") });

        await Assert.ThrowsAsync<CrossTenantWriteException>(() => db.SaveChangesAsync(Ct));
    }

    [Fact]
    public async Task UpdateByAttachingOtherCooksTemplateId_FailsAndLeavesTemplateUnchanged()
    {
        var a = await CookGraph.SeedAsync(fixture, Ct);
        var b = await CookGraph.SeedAsync(fixture, Ct);
        var bTemplate = b.Rows.Single(row => row.Entity == typeof(MessageTemplate));

        await using (var db = fixture.CreateContext(a.CookId))
        {
            db.MessageTemplates.Update(new MessageTemplate
            {
                Id = bTemplate.Id,
                CookId = a.CookId,
                Key = "welcome",
                Lang = Language.Ru,
                Text = "A's text",
            });

            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => db.SaveChangesAsync(Ct));
        }

        await using var check = fixture.CreateContext(cookId: null);
        var saved = await check.MessageTemplates.IgnoreQueryFilters().SingleAsync(t => t.Id == bTemplate.Id, Ct);
        Assert.Equal(b.CookId, saved.CookId);
        Assert.Equal("Xush kelibsiz", saved.Text);
    }

    [Fact]
    public async Task AuditEntryForOtherCook_InCookContext_Throws()
    {
        var a = await CookGraph.SeedAsync(fixture, Ct);
        var b = await CookGraph.SeedAsync(fixture, Ct);

        await using var db = fixture.CreateContext(a.CookId);
        db.AuditLog.Add(new AuditLogEntry
        {
            ActorType = AuditActorType.Cook,
            ActorUserId = a.OwnerUserId,
            CookId = b.CookId,
            Action = "payment_marked",
        });

        await Assert.ThrowsAsync<CrossTenantWriteException>(() => db.SaveChangesAsync(Ct));
    }

    private static Dish NewDish(long cookId, string name) =>
        new() { CookId = cookId, Name = name, Category = DishCategory.Salad, Price = 15_000 };
}
