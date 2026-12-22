using Microsoft.EntityFrameworkCore;
using Npgsql;
using Preppa.Domain.Cooks;
using Preppa.Domain.Delivery;
using Preppa.Domain.Finance;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;
using Preppa.Domain.Platform;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Tests.Tenancy;

namespace Preppa.Infrastructure.Tests.Schema;

/// <summary>Constraints the database itself enforces, whatever the application code does.</summary>
public sealed class ConstraintTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CookGraph_SeedsWithoutErrors()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);

        await using var db = fixture.CreateContext(cookId: null);
        foreach (var row in graph.Rows)
        {
            Assert.True(await DbAssert.ExistsIgnoringFiltersAsync(db, row, Ct), $"{row.Entity.Name} {row.Id} is missing");
        }
    }

    [Fact]
    public async Task MessageTemplates_SharedTemplateWithSameKeyAndLang_IsRejected()
    {
        var key = $"shared_{CookGraph.NewToken()}";
        await using (var db = fixture.CreateContext(cookId: null))
        {
            db.MessageTemplates.Add(new MessageTemplate { Key = key, Lang = Language.Uz, Text = "Salom" });
            await db.SaveChangesAsync(Ct);
        }

        await using var second = fixture.CreateContext(cookId: null);
        second.MessageTemplates.Add(new MessageTemplate { Key = key, Lang = Language.Uz, Text = "Assalomu alaykum" });

        await DbAssert.ViolatesAsync(PostgresErrorCodes.UniqueViolation, () => second.SaveChangesAsync(Ct));
    }

    /// <summary>Cook handover (docs/superpowers/specs/2026-12-10-cook-handover.md §4): an admin-made cook has no owner yet,
    /// but an owner that is set must still be a real user.</summary>
    [Fact]
    public async Task Cooks_OwnerUserId_CanBeNull_ButMustReferenceAUserWhenSet()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        await using var db = fixture.CreateContext(cookId: null);

        await db.Database.ExecuteSqlAsync($"UPDATE cooks SET owner_user_id = NULL WHERE id = {graph.CookId}", Ct);

        Assert.True(await db.Database.SqlQuery<bool>($"SELECT owner_user_id IS NULL AS \"Value\" FROM cooks WHERE id = {graph.CookId}").SingleAsync(Ct));
        var unknown = await Assert.ThrowsAsync<PostgresException>(
            () => db.Database.ExecuteSqlAsync($"UPDATE cooks SET owner_user_id = {long.MaxValue} WHERE id = {graph.CookId}", Ct));
        Assert.Equal((PostgresErrorCodes.ForeignKeyViolation, "fk_cooks_users_owner_user_id"), (unknown.SqlState, unknown.ConstraintName));
    }

    private static Invite NewInvite(InviteType type, long createdBy, long? cookId, string? expectedPhone = null, DateTimeOffset? usedAt = null) => new()
    {
        Type = type,
        Token = CookGraph.NewToken(),
        CreatedBy = createdBy,
        CookId = cookId,
        ExpectedPhone = expectedPhone,
        UsedBy = usedAt is null ? null : createdBy,
        UsedAt = usedAt,
        ExpiresAt = DateTimeOffset.UtcNow.AddDays(7),
        CreatedAt = DateTimeOffset.UtcNow,
    };

    /// <summary>Cook handover PR2 (spec §5): a handover link always names its cook, the other invites never do.</summary>
    [Theory]
    [InlineData(InviteType.CookHandover, false)]
    [InlineData(InviteType.Cook, true)]
    [InlineData(InviteType.Admin, true)]
    public async Task Invites_CookIdGoesWithTheHandoverTypeOnly(InviteType type, bool withCook)
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        await using var db = fixture.CreateContext(cookId: null);
        db.Invites.Add(NewInvite(type, graph.OwnerUserId, withCook ? graph.CookId : null));

        await DbAssert.ViolatesAsync(PostgresErrorCodes.CheckViolation, () => db.SaveChangesAsync(Ct), "ck_invites_cook_id");
    }

    [Fact]
    public async Task Invites_HandoverWithItsCook_AndOtherTypesWithout_AreAccepted()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        await using var db = fixture.CreateContext(cookId: null);
        db.Invites.Add(NewInvite(InviteType.CookHandover, graph.OwnerUserId, graph.CookId, "+998901234567"));
        db.Invites.Add(NewInvite(InviteType.Cook, graph.OwnerUserId, null));
        db.Invites.Add(NewInvite(InviteType.Admin, graph.OwnerUserId, null));

        await db.SaveChangesAsync(Ct);
    }

    [Fact]
    public async Task Invites_HandoverCookMustExist()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        await using var db = fixture.CreateContext(cookId: null);
        db.Invites.Add(NewInvite(InviteType.CookHandover, graph.OwnerUserId, long.MaxValue));

        await DbAssert.ViolatesAsync(PostgresErrorCodes.ForeignKeyViolation, () => db.SaveChangesAsync(Ct), "fk_invites_cooks_cook_id");
    }

    [Theory]
    [InlineData(InviteType.CookHandover, "998901234567")]
    [InlineData(InviteType.CookHandover, "+99890 123")]
    [InlineData(InviteType.Cook, "+998901234567")]
    public async Task Invites_ExpectedPhone_IsE164_AndOnlyOnAHandover(InviteType type, string phone)
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        await using var db = fixture.CreateContext(cookId: null);
        db.Invites.Add(NewInvite(type, graph.OwnerUserId, type == InviteType.CookHandover ? graph.CookId : null, phone));

        await DbAssert.ViolatesAsync(PostgresErrorCodes.CheckViolation, () => db.SaveChangesAsync(Ct), "ck_invites_expected_phone");
    }

    [Fact]
    public async Task Invites_OnlyOneOpenHandoverPerCook()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        await using (var db = fixture.CreateContext(cookId: null))
        {
            db.Invites.Add(NewInvite(InviteType.CookHandover, graph.OwnerUserId, graph.CookId));
            await db.SaveChangesAsync(Ct);
        }

        await using var second = fixture.CreateContext(cookId: null);
        second.Invites.Add(NewInvite(InviteType.CookHandover, graph.OwnerUserId, graph.CookId));

        await DbAssert.ViolatesAsync(PostgresErrorCodes.UniqueViolation, () => second.SaveChangesAsync(Ct), "ux_invites_open_handover");
    }

    [Fact]
    public async Task Invites_UsedHandover_DoesNotBlockANewOne()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        await using var db = fixture.CreateContext(cookId: null);
        db.Invites.Add(NewInvite(InviteType.CookHandover, graph.OwnerUserId, graph.CookId, usedAt: DateTimeOffset.UtcNow));
        db.Invites.Add(NewInvite(InviteType.CookHandover, graph.OwnerUserId, graph.CookId));

        await db.SaveChangesAsync(Ct);
    }

    [Fact]
    public async Task CookRegistrations_HandoverPhoneStep_IsAllowed()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        await using var db = fixture.CreateContext(cookId: null);
        var user = CookGraph.NewUser("Dilnoza");
        db.Users.Add(user);
        await db.SaveChangesAsync(Ct);
        db.RegistrationDrafts.Add(new RegistrationDraft
        {
            UserId = user.Id,
            Step = RegistrationStep.HandoverPhone,
            HandoverInviteId = graph.CookId,
            CreatedAt = DateTimeOffset.UtcNow,
        });

        await db.SaveChangesAsync(Ct);
    }

    [Fact]
    public async Task OptionalCompositeReference_CanBeNull()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);

        long newProfileId;
        await using (var db = fixture.CreateContext(cookId: null))
        {
            // Insert with the nullable part of (address_id, cook_id) left null.
            var user = CookGraph.NewUser("Dilshod");
            db.Users.Add(user);
            await db.SaveChangesAsync(Ct);
            var profile = new CookCustomer { CookId = graph.CookId, UserId = user.Id, DefaultAddressId = null };
            db.CookCustomers.Add(profile);

            // Sever an existing reference: only address_id may become null, never cook_id.
            var existing = await db.CookCustomers.IgnoreQueryFilters()
                .SingleAsync(c => c.Id == graph.CookCustomerId, Ct);
            existing.DefaultAddressId = null;
            await db.SaveChangesAsync(Ct);
            newProfileId = profile.Id;
        }

        await using var check = fixture.CreateContext(cookId: null);
        var saved = await check.CookCustomers.IgnoreQueryFilters()
            .Where(c => c.Id == newProfileId || c.Id == graph.CookCustomerId)
            .ToListAsync(Ct);
        Assert.Equal(2, saved.Count);
        Assert.All(saved, c => Assert.Null(c.DefaultAddressId));
        Assert.All(saved, c => Assert.Equal(graph.CookId, c.CookId));
    }

    [Fact]
    public async Task Orders_SecondActiveOrderForSameMenuAndCustomer_IsRejected_ButAllowedAfterCancel()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);

        await using (var db = fixture.CreateContext(cookId: null))
        {
            db.Orders.Add(NewOrderFor(graph));
            await DbAssert.ViolatesAsync(
                PostgresErrorCodes.UniqueViolation,
                () => db.SaveChangesAsync(Ct),
                "ix_orders_menu_id_cook_customer_id");
        }

        await using (var db = fixture.CreateContext(cookId: null))
        {
            var first = await db.Orders.IgnoreQueryFilters().SingleAsync(o => o.Id == graph.OrderId, Ct);
            first.Status = OrderStatus.Cancelled;
            await db.SaveChangesAsync(Ct);

            db.Orders.Add(NewOrderFor(graph));
            await db.SaveChangesAsync(Ct);
        }
    }

    [Fact]
    public async Task Orders_SameClientRequestId_IsRejected()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        await using var db = fixture.CreateContext(cookId: null);
        var otherCustomer = await AddCustomerAsync(db, graph);

        var retry = CookGraph.NewOrder(graph.CookId, graph.MenuId, otherCustomer.Id, graph.AddressId, otherCustomer.UserId);
        retry.ClientRequestId = graph.OrderClientRequestId;
        db.Orders.Add(retry);

        await DbAssert.ViolatesAsync(
            PostgresErrorCodes.UniqueViolation,
            () => db.SaveChangesAsync(Ct),
            "ix_orders_client_request_id");
    }

    [Fact]
    public async Task Orders_TotalNotEqualToSubtotalPlusFeeMinusDiscount_IsRejected()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        await using var db = fixture.CreateContext(cookId: null);
        var otherCustomer = await AddCustomerAsync(db, graph);

        var order = CookGraph.NewOrder(graph.CookId, graph.MenuId, otherCustomer.Id, graph.AddressId, otherCustomer.UserId);
        order.Total = order.Subtotal; // delivery fee forgotten
        db.Orders.Add(order);

        await DbAssert.ViolatesAsync(
            PostgresErrorCodes.CheckViolation,
            () => db.SaveChangesAsync(Ct),
            "ck_orders_total_matches_parts");
    }

    [Fact]
    public async Task OrderItems_LineTotalNotEqualToQtyTimesUnitPrice_IsRejected()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        await using var db = fixture.CreateContext(cookId: null);

        db.OrderItems.Add(new OrderItem
        {
            CookId = graph.CookId,
            OrderId = graph.OrderId,
            MenuItemId = graph.MenuItemId,
            Qty = 2,
            UnitPrice = 30_000,
            LineTotal = 30_000,
        });

        await DbAssert.ViolatesAsync(
            PostgresErrorCodes.CheckViolation,
            () => db.SaveChangesAsync(Ct),
            "ck_order_items_line_total_matches");
    }

    // ---- Step 17: sets ----

    [Fact]
    public async Task MenuItems_NeitherDishNorSet_OrBoth_AreRejected()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        foreach (var (dishId, setId) in new (long?, long?)[] { (null, null), (graph.DishId, graph.SetId) })
        {
            await using var db = fixture.CreateContext(cookId: null);
            db.DailyMenuItems.Add(new DailyMenuItem { CookId = graph.CookId, MenuId = graph.MenuId, DishId = dishId, SetId = setId, Price = 1 });
            await DbAssert.ViolatesAsync(PostgresErrorCodes.CheckViolation, () => db.SaveChangesAsync(Ct), "ck_daily_menu_items_dish_or_set");
        }
    }

    [Fact]
    public async Task MenuItems_SameDishOrSetTwiceOnOneMenu_IsRejected()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        foreach (var (dishId, setId) in new (long?, long?)[] { (graph.DishId, null), (null, graph.SetId) })
        {
            await using var db = fixture.CreateContext(cookId: null);
            db.DailyMenuItems.Add(new DailyMenuItem { CookId = graph.CookId, MenuId = graph.MenuId, DishId = dishId, SetId = setId, Price = 1, Listed = false });
            await DbAssert.ViolatesAsync(PostgresErrorCodes.UniqueViolation, () => db.SaveChangesAsync(Ct));
        }
    }

    [Fact]
    public async Task MenuItems_ListedDefaultsToTrue_AndMenusToSeparate()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        await using var db = fixture.CreateContext(cookId: null);
        var dish = new Dish { CookId = graph.CookId, Name = "Non", Category = DishCategory.Other, Price = 3_000 };
        db.Dishes.Add(dish);
        await db.SaveChangesAsync(Ct);

        // Raw inserts without the new columns: what rows written before step 17 get.
        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO daily_menu_items (cook_id, menu_id, dish_id, price, sold_count, sold_out) VALUES ({graph.CookId}, {graph.MenuId}, {dish.Id}, 3000, 0, false)",
            Ct);
        var listed = await db.DailyMenuItems.IgnoreQueryFilters().Where(item => item.MenuId == graph.MenuId && item.DishId == dish.Id)
            .Select(item => item.Listed).SingleAsync(Ct);
        var menuId = await db.Database.SqlQuery<long>(
            $"INSERT INTO daily_menus (cook_id, date, deadline_at, status, close_failures) VALUES ({graph.CookId}, '2027-01-05', now(), 'draft', 0) RETURNING id AS \"Value\"")
            .ToListAsync(Ct);
        var mode = await db.DailyMenus.IgnoreQueryFilters().Where(menu => menu.Id == menuId[0]).Select(menu => menu.SellMode).SingleAsync(Ct);

        Assert.True(listed);
        Assert.Equal(MenuSellMode.Separate, mode);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    public async Task SetItems_QtyOutside1To9_IsRejected(int qty)
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        await using var db = fixture.CreateContext(cookId: null);
        var bread = new Dish { CookId = graph.CookId, Name = "Non", Category = DishCategory.Other, Price = 3_000 };
        db.Dishes.Add(bread);
        await db.SaveChangesAsync(Ct);

        db.DishSetItems.Add(new DishSetItem { CookId = graph.CookId, SetId = graph.SetId, DishId = bread.Id, Qty = qty });
        await DbAssert.ViolatesAsync(PostgresErrorCodes.CheckViolation, () => db.SaveChangesAsync(Ct), "ck_dish_set_items_qty_range");

        db.ChangeTracker.Clear();
        db.DailyMenuSetItems.Add(new DailyMenuSetItem { CookId = graph.CookId, MenuItemId = graph.SetMenuItemId, DishId = bread.Id, Qty = qty });
        await DbAssert.ViolatesAsync(PostgresErrorCodes.CheckViolation, () => db.SaveChangesAsync(Ct), "ck_daily_menu_set_items_qty_range");
    }

    [Fact]
    public async Task DishSets_PriceBelowOneOrLongName_IsRejected()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        await using (var db = fixture.CreateContext(cookId: null))
        {
            db.DishSets.Add(new DishSet { CookId = graph.CookId, Name = "Arzon", Price = 0 });
            await DbAssert.ViolatesAsync(PostgresErrorCodes.CheckViolation, () => db.SaveChangesAsync(Ct), "ck_dish_sets_price_positive");
        }

        await using (var db = fixture.CreateContext(cookId: null))
        {
            db.DishSets.Add(new DishSet { CookId = graph.CookId, Name = new string('a', DishSet.MaxName + 1), Price = 1 });
            await DbAssert.ViolatesAsync(PostgresErrorCodes.CheckViolation, () => db.SaveChangesAsync(Ct), "ck_dish_sets_name_length");
        }
    }

    [Fact]
    public async Task SetItems_SameDishTwiceInOneSet_IsRejected()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        await using var db = fixture.CreateContext(cookId: null);
        db.DishSetItems.Add(new DishSetItem { CookId = graph.CookId, SetId = graph.SetId, DishId = graph.DishId, Qty = 1 });
        await DbAssert.ViolatesAsync(PostgresErrorCodes.UniqueViolation, () => db.SaveChangesAsync(Ct));
    }

    [Fact]
    public async Task Dishes_CategoryOther_IsAccepted()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        await using var db = fixture.CreateContext(cookId: null);
        db.Dishes.Add(new Dish { CookId = graph.CookId, Name = "Non", Category = DishCategory.Other, Price = 3_000 });
        await db.SaveChangesAsync(Ct);
    }

    [Fact]
    public async Task MenuItems_SoldCountAbovePortionLimit_IsRejected()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        await using var db = fixture.CreateContext(cookId: null);

        db.DailyMenuItems.Add(new DailyMenuItem
        {
            CookId = graph.CookId,
            MenuId = graph.MenuId,
            DishId = graph.DishId,
            Price = 30_000,
            PortionLimit = 5,
            SoldCount = 6,
        });

        await DbAssert.ViolatesAsync(
            PostgresErrorCodes.CheckViolation,
            () => db.SaveChangesAsync(Ct),
            "ck_daily_menu_items_sold_count_within_limit");
    }

    [Fact]
    public async Task Invoices_SameCookAndPeriodTwice_IsRejected()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        await using var db = fixture.CreateContext(cookId: null);

        // CookGraph already billed November 2026; GenerateInvoices running twice must not bill it again.
        db.Invoices.Add(new Invoice
        {
            CookId = graph.CookId,
            PeriodStart = new DateOnly(2026, 11, 1),
            PeriodEnd = new DateOnly(2026, 12, 1),
            Amount = 99_000,
            DueAt = new DateTimeOffset(2026, 12, 8, 0, 0, 0, TimeSpan.Zero),
        });

        await DbAssert.ViolatesAsync(
            PostgresErrorCodes.UniqueViolation,
            () => db.SaveChangesAsync(Ct),
            "ix_invoices_cook_id_period_start");
    }

    [Theory]
    [InlineData(LedgerEntryType.OrderCharge, 30_000)]
    [InlineData(LedgerEntryType.OrderCharge, 0)] // a 0 so'm order gets no ledger entry at all
    [InlineData(LedgerEntryType.Payment, -30_000)]
    [InlineData(LedgerEntryType.Adjustment, 0)]
    public async Task LedgerEntries_AmountSignMustMatchType(LedgerEntryType type, long amount)
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        await using var db = fixture.CreateContext(cookId: null);

        db.LedgerEntries.Add(new LedgerEntry
        {
            CookId = graph.CookId,
            CookCustomerId = graph.CookCustomerId,
            Type = type,
            Amount = amount,
        });

        await DbAssert.ViolatesAsync(
            PostgresErrorCodes.CheckViolation,
            () => db.SaveChangesAsync(Ct),
            "ck_ledger_entries_amount_sign");
    }

    [Fact]
    public async Task OptionalCompositeReferences_InMoneyTables_CanBeNull()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);

        var payment = new Payment
        {
            CookId = graph.CookId,
            CookCustomerId = graph.CookCustomerId,
            Amount = 10_000,
            Method = PaymentMethod.Card,
            Status = PaymentStatus.Confirmed,
            CourierLinkId = null,
        };
        var adjustment = new LedgerEntry
        {
            CookId = graph.CookId,
            CookCustomerId = graph.CookCustomerId,
            Type = LedgerEntryType.Adjustment,
            Amount = 1_000,
            OrderId = null,
            PaymentId = null,
        };
        await using (var db = fixture.CreateContext(cookId: null))
        {
            db.AddRange(payment, adjustment);
            await db.SaveChangesAsync(Ct);
        }

        await using var check = fixture.CreateContext(cookId: null);
        var savedPayment = await check.Payments.IgnoreQueryFilters().SingleAsync(p => p.Id == payment.Id, Ct);
        var savedEntry = await check.LedgerEntries.IgnoreQueryFilters().SingleAsync(e => e.Id == adjustment.Id, Ct);

        Assert.Null(savedPayment.CourierLinkId);
        Assert.Null(savedEntry.OrderId);
        Assert.Null(savedEntry.PaymentId);
        Assert.All(
            [savedPayment.CookId, savedEntry.CookId],
            cookId => Assert.Equal(graph.CookId, cookId));
    }

    [Fact]
    public async Task Users_WithNeitherTelegramIdNorPhone_IsRejected()
    {
        await using var db = fixture.CreateContext(cookId: null);
        db.Users.Add(new User { TelegramUserId = null, FirstName = "Noma'lum", Phone = null });

        await DbAssert.ViolatesAsync(
            PostgresErrorCodes.CheckViolation,
            () => db.SaveChangesAsync(Ct),
            "ck_users_telegram_or_phone");
    }

    /// <summary>Somebody whose data was erased has neither, and several of them do not collide.</summary>
    [Fact]
    public async Task Users_DeletedWithNeitherTelegramIdNorPhone_AreAccepted()
    {
        await using var db = fixture.CreateContext(cookId: null);
        db.Users.AddRange(
            new User { FirstName = ForgottenCustomer.Blank, DeletedAt = DateTimeOffset.UtcNow },
            new User { FirstName = ForgottenCustomer.Name(Language.Uz), DeletedAt = DateTimeOffset.UtcNow });

        await db.SaveChangesAsync(Ct);
    }

    [Fact]
    public async Task Users_PhoneNotE164_IsRejected()
    {
        await using var db = fixture.CreateContext(cookId: null);
        db.Users.Add(new User { TelegramUserId = null, FirstName = "Bahrom", Phone = "90 123 45 67" });

        await DbAssert.ViolatesAsync(
            PostgresErrorCodes.CheckViolation,
            () => db.SaveChangesAsync(Ct),
            "ck_users_phone_e164");
    }

    [Fact]
    public async Task Users_PhoneCustomersWithoutTelegramId_CanCoexist()
    {
        await using var db = fixture.CreateContext(cookId: null);
        db.Users.AddRange(
            new User { TelegramUserId = null, FirstName = "Bahrom", Phone = "+998901000001" },
            new User { TelegramUserId = null, FirstName = "Gulnora", Phone = "+998901000002" });

        await db.SaveChangesAsync(Ct);
    }

    [Fact]
    public async Task CourierLinks_WithPayment_CannotBeDeleted_ButTheirTokenCanBeRevoked()
    {
        // CookGraph's courier link has a courier-entered payment: who took the cash must stay on record.
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        await using var db = fixture.CreateContext(cookId: null);

        var deleted = Assert.IsType<PostgresException>(
            (await Assert.ThrowsAnyAsync<Exception>(() => db.CourierLinks.IgnoreQueryFilters()
                .Where(link => link.Id == graph.CourierLinkId)
                .ExecuteDeleteAsync(Ct))).GetBaseException());
        Assert.Equal(PostgresErrorCodes.RestrictViolation, deleted.SqlState);

        var revokedAt = new DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);
        var revoked = await db.CourierLinks.IgnoreQueryFilters()
            .Where(link => link.Id == graph.CourierLinkId)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(link => link.Token, (string?)null).SetProperty(link => link.RevokedAt, revokedAt),
                Ct);

        Assert.Equal(1, revoked);
        var payment = await db.Payments.IgnoreQueryFilters().SingleAsync(p => p.Id == graph.PaymentId, Ct);
        Assert.Equal(graph.CourierLinkId, payment.CourierLinkId);
    }

    [Theory]
    [InlineData(false, false)] // no token and not revoked
    [InlineData(true, true)] // revoked but the token still opens the page
    public async Task CourierLinks_TokenAndRevokedAtMustAgree(bool hasToken, bool isRevoked)
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        await using var db = fixture.CreateContext(cookId: null);
        db.CourierLinks.Add(new CourierLink
        {
            CookId = graph.CookId,
            MenuId = graph.MenuId,
            Token = hasToken ? CookGraph.NewToken() : null,
            RevokedAt = isRevoked ? DateTimeOffset.UtcNow : null,
            ExpiresAt = DateTimeOffset.UtcNow.AddHours(24),
        });

        await DbAssert.ViolatesAsync(
            PostgresErrorCodes.CheckViolation,
            () => db.SaveChangesAsync(Ct),
            "ck_courier_links_token_or_revoked");
    }

    [Theory]
    [InlineData(false, true)] // a pending payment without its courier link
    [InlineData(true, false)] // a pending payment without its order
    public async Task Payments_PendingNeedsCourierLinkAndOrder(bool hasLink, bool hasOrder)
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        await using var db = fixture.CreateContext(cookId: null);
        db.Payments.Add(new Payment
        {
            CookId = graph.CookId,
            CookCustomerId = graph.CookCustomerId,
            Amount = 1_000,
            Method = PaymentMethod.Cash,
            Status = PaymentStatus.Pending,
            CourierLinkId = hasLink ? graph.CourierLinkId : null,
            OrderId = hasOrder ? graph.OrderId : null,
        });

        await DbAssert.ViolatesAsync(PostgresErrorCodes.CheckViolation, () => db.SaveChangesAsync(Ct), "ck_payments_pending_courier");
    }

    [Fact]
    public async Task Payments_OnePendingPerOrder()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        await using var db = fixture.CreateContext(cookId: null);
        db.Payments.Add(new Payment
        {
            CookId = graph.CookId,
            CookCustomerId = graph.CookCustomerId,
            Amount = 1_000,
            Method = PaymentMethod.Cash,
            Status = PaymentStatus.Pending,
            CourierLinkId = graph.CourierLinkId,
            OrderId = graph.OrderId,
        });

        await DbAssert.ViolatesAsync(PostgresErrorCodes.UniqueViolation, () => db.SaveChangesAsync(Ct), "ux_payments_pending_order");
    }

    [Fact]
    public async Task Payments_OrderOfAnotherCook_IsRejected()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        var other = await CookGraph.SeedAsync(fixture, Ct);
        await using var db = fixture.CreateContext(cookId: null);
        db.Payments.Add(new Payment
        {
            CookId = graph.CookId,
            CookCustomerId = graph.CookCustomerId,
            Amount = 1_000,
            Method = PaymentMethod.Cash,
            Status = PaymentStatus.Confirmed,
            OrderId = other.OrderId,
        });

        await DbAssert.ViolatesAsync(PostgresErrorCodes.ForeignKeyViolation, () => db.SaveChangesAsync(Ct), null);
    }

    [Fact]
    public async Task MenuPosts_PendingTargetHasNoMessage_ButAPostedOneMust()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        await using var db = fixture.CreateContext(cookId: null);
        var otherGroup = new TgGroup
        {
            CookId = graph.CookId,
            CookBotId = graph.CookBotId,
            ChatId = -CookGraph.NextTelegramId(),
            Title = "Bank ofisi",
            BotStatus = GroupBotStatus.Member,
            LinkedAt = DateTimeOffset.UtcNow,
        };
        db.TgGroups.Add(otherGroup);
        await db.SaveChangesAsync(Ct);

        var target = new MenuPost { CookId = graph.CookId, MenuId = graph.MenuId, GroupId = otherGroup.Id };
        db.MenuPosts.Add(target);
        await db.SaveChangesAsync(Ct);
        Assert.Equal(MenuPostStatus.Pending, target.Status);

        target.Status = MenuPostStatus.Posted;
        await DbAssert.ViolatesAsync(
            PostgresErrorCodes.CheckViolation,
            () => db.SaveChangesAsync(Ct),
            "ck_menu_posts_posted_has_message");
    }

    [Fact]
    public async Task DailyMenus_NegativeCloseFailures_IsRejected()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        await using var db = fixture.CreateContext(cookId: null);
        var menu = await db.DailyMenus.IgnoreQueryFilters().SingleAsync(m => m.Id == graph.MenuId, Ct);
        menu.CloseFailures = -1;

        await DbAssert.ViolatesAsync(
            PostgresErrorCodes.CheckViolation,
            () => db.SaveChangesAsync(Ct),
            "ck_daily_menus_close_failures_non_negative");
    }

    [Theory]
    [InlineData(AuditActorType.Cook, false, false, "ck_audit_log_actor_user")] // a cook action without the cook's user
    [InlineData(AuditActorType.System, true, false, "ck_audit_log_actor_user")] // a system action with a user
    [InlineData(AuditActorType.Courier, false, false, "ck_audit_log_courier_link")] // a courier action without its link
    public async Task AuditLog_ActorColumnsMustMatchActorType(
        AuditActorType actorType, bool withUser, bool withCourierLink, string constraint)
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        await using var db = fixture.CreateContext(cookId: null);
        db.AuditLog.Add(new AuditLogEntry
        {
            ActorType = actorType,
            ActorUserId = withUser ? graph.OwnerUserId : null,
            CourierLinkId = withCourierLink ? graph.CourierLinkId : null,
            CookId = graph.CookId,
            Action = "payment_marked",
        });

        await DbAssert.ViolatesAsync(PostgresErrorCodes.CheckViolation, () => db.SaveChangesAsync(Ct), constraint);
    }

    public static TheoryData<string, string> BrokenAddresses() => new()
    {
        { "shared_without_point", "ck_addresses_shared_point" },
        { "shared_with_customer", "ck_addresses_kind_owner" },
        { "personal_without_customer", "ck_addresses_kind_owner" },
        { "personal_with_contact", "ck_addresses_kind_owner" },
        { "personal_without_point_or_text", "ck_addresses_point_or_text" },
        { "half_a_point", "ck_addresses_point_pair" },
        { "point_out_of_range", "ck_addresses_point_range" },
    };

    [Theory]
    [MemberData(nameof(BrokenAddresses))]
    public async Task Addresses_KindPointAndOwnerRules(string broken, string constraint)
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        await using var db = fixture.CreateContext(graph.CookId);
        var shared = new Address { CookId = graph.CookId, Name = "IT Park", Lat = 41.3, Lng = 69.2 };
        var personal = new Address
        {
            CookId = graph.CookId, Kind = AddressKind.Personal, CookCustomerId = graph.CookCustomerId, Name = "Uy",
            Lat = 41.3, Lng = 69.2,
        };
        var address = broken switch
        {
            "shared_without_point" => Change(shared, a => { a.Lat = null; a.Lng = null; a.AddressText = "Matn"; }),
            "shared_with_customer" => Change(shared, a => a.CookCustomerId = graph.CookCustomerId),
            "personal_without_customer" => Change(personal, a => a.CookCustomerId = null),
            "personal_with_contact" => Change(personal, a => a.ContactPhone = "+998901234567"),
            "personal_without_point_or_text" => Change(personal, a => { a.Lat = null; a.Lng = null; a.AddressText = "  "; }),
            "half_a_point" => Change(personal, a => a.Lng = null),
            "point_out_of_range" => Change(shared, a => a.Lat = 91),
            _ => throw new ArgumentOutOfRangeException(nameof(broken)),
        };
        db.Addresses.Add(address);

        await DbAssert.ViolatesAsync(PostgresErrorCodes.CheckViolation, () => db.SaveChangesAsync(Ct), constraint);
    }

    [Fact]
    public async Task Addresses_PersonalWithTextOnly_And_SameClientRequestIdTwice()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        var requestId = Guid.NewGuid();
        await using (var db = fixture.CreateContext(graph.CookId))
        {
            db.Addresses.Add(new Address
            {
                CookId = graph.CookId, Kind = AddressKind.Personal, CookCustomerId = graph.CookCustomerId, Name = "Uy",
                AddressText = "Chilonzor 9, 12-xonadon", ClientRequestId = requestId,
            });
            await db.SaveChangesAsync(Ct); // a phone customer's address the cook typed: no point, text only
        }

        await using var again = fixture.CreateContext(graph.CookId);
        again.Addresses.Add(new Address
        {
            CookId = graph.CookId, Kind = AddressKind.Personal, CookCustomerId = graph.CookCustomerId, Name = "Uy",
            Lat = 41.3, Lng = 69.2, ClientRequestId = requestId,
        });
        await DbAssert.ViolatesAsync(PostgresErrorCodes.UniqueViolation, () => again.SaveChangesAsync(Ct));
    }

    private static Address Change(Address address, Action<Address> change)
    {
        change(address);
        return address;
    }

    private static Order NewOrderFor(CookGraph graph) =>
        CookGraph.NewOrder(graph.CookId, graph.MenuId, graph.CookCustomerId, graph.AddressId, graph.CustomerUserId);

    private static async Task<CookCustomer> AddCustomerAsync(PreppaDbContext db, CookGraph graph)
    {
        var user = CookGraph.NewUser("Nodira");
        db.Users.Add(user);
        await db.SaveChangesAsync(Ct);

        var profile = new CookCustomer { CookId = graph.CookId, UserId = user.Id, DefaultAddressId = graph.AddressId };
        db.CookCustomers.Add(profile);
        await db.SaveChangesAsync(Ct);
        return profile;
    }
}
