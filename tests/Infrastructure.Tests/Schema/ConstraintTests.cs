using Microsoft.EntityFrameworkCore;
using Npgsql;
using Oshpazim.Domain.Bonuses;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Orders;
using Oshpazim.Domain.Platform;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Tests.Tenancy;

namespace Oshpazim.Infrastructure.Tests.Schema;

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

    [Fact]
    public async Task OptionalCompositeReference_CanBeNull()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);

        long newProfileId;
        await using (var db = fixture.CreateContext(cookId: null))
        {
            // Insert with the nullable part of (office_id, cook_id) left null.
            var user = CookGraph.NewUser("Dilshod");
            db.Users.Add(user);
            await db.SaveChangesAsync(Ct);
            var profile = new CookCustomer { CookId = graph.CookId, UserId = user.Id, OfficeId = null };
            db.CookCustomers.Add(profile);

            // Sever an existing reference: only office_id may become null, never cook_id.
            var existing = await db.CookCustomers.IgnoreQueryFilters()
                .SingleAsync(c => c.Id == graph.CookCustomerId, Ct);
            existing.OfficeId = null;
            await db.SaveChangesAsync(Ct);
            newProfileId = profile.Id;
        }

        await using var check = fixture.CreateContext(cookId: null);
        var saved = await check.CookCustomers.IgnoreQueryFilters()
            .Where(c => c.Id == newProfileId || c.Id == graph.CookCustomerId)
            .ToListAsync(Ct);
        Assert.Equal(2, saved.Count);
        Assert.All(saved, c => Assert.Null(c.OfficeId));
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

        var retry = CookGraph.NewOrder(graph.CookId, graph.MenuId, otherCustomer.Id, graph.OfficeId, otherCustomer.UserId);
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

        var order = CookGraph.NewOrder(graph.CookId, graph.MenuId, otherCustomer.Id, graph.OfficeId, otherCustomer.UserId);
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

        var rule = new BonusRule
        {
            CookId = graph.CookId,
            OfficeId = null,
            Type = BonusType.Discount,
            Threshold = 20,
            Value = "{\"percent\": 5}",
        };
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
        BonusApplication application;
        await using (var db = fixture.CreateContext(cookId: null))
        {
            db.AddRange(rule, payment, adjustment);
            await db.SaveChangesAsync(Ct);

            application = new BonusApplication
            {
                CookId = graph.CookId,
                RuleId = rule.Id,
                MenuId = graph.MenuId,
                OfficeId = graph.OfficeId,
                OrderId = null,
                Amount = 0,
            };
            db.Add(application);
            await db.SaveChangesAsync(Ct);
        }

        await using var check = fixture.CreateContext(cookId: null);
        var savedRule = await check.BonusRules.IgnoreQueryFilters().SingleAsync(r => r.Id == rule.Id, Ct);
        var savedPayment = await check.Payments.IgnoreQueryFilters().SingleAsync(p => p.Id == payment.Id, Ct);
        var savedEntry = await check.LedgerEntries.IgnoreQueryFilters().SingleAsync(e => e.Id == adjustment.Id, Ct);
        var savedApplication = await check.BonusApplications.IgnoreQueryFilters()
            .SingleAsync(a => a.Id == application.Id, Ct);

        Assert.Null(savedRule.OfficeId);
        Assert.Null(savedPayment.CourierLinkId);
        Assert.Null(savedEntry.OrderId);
        Assert.Null(savedEntry.PaymentId);
        Assert.Null(savedApplication.OrderId);
        Assert.All(
            [savedRule.CookId, savedPayment.CookId, savedEntry.CookId, savedApplication.CookId],
            cookId => Assert.Equal(graph.CookId, cookId));
    }

    private static Order NewOrderFor(CookGraph graph) =>
        CookGraph.NewOrder(graph.CookId, graph.MenuId, graph.CookCustomerId, graph.OfficeId, graph.CustomerUserId);

    private static async Task<CookCustomer> AddCustomerAsync(OshpazimDbContext db, CookGraph graph)
    {
        var user = CookGraph.NewUser("Nodira");
        db.Users.Add(user);
        await db.SaveChangesAsync(Ct);

        var profile = new CookCustomer { CookId = graph.CookId, UserId = user.Id, OfficeId = graph.OfficeId };
        db.CookCustomers.Add(profile);
        await db.SaveChangesAsync(Ct);
        return profile;
    }
}
