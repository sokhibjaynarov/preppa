using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Cooks;
using Oshpazim.Api.Deadlines;
using Oshpazim.Api.Tests.Customers;
using Oshpazim.Api.Tests.Seed;
using Oshpazim.Api.Tests.Telegram;
using Oshpazim.Domain.Analytics;
using Oshpazim.Domain.Bonuses;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Orders;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using Oshpazim.Tests.Shared;
using static Oshpazim.Api.Tests.Deadlines.DeadlineWorld;

namespace Oshpazim.Api.Tests.Deadlines;

/// <summary>
/// CloseDeadlines through the whole API (SPEC "Qabul mezonlari", step 7): the summary's three lists reach the cook
/// through the platform bot, bonuses and the ledger are written once, a broken menu fails alone and alerts the owners
/// after three failures in a row, and the group post turns into "Qabul yopildi".
/// </summary>
public sealed class CloseDeadlinesTests(ApiPostgresFixture fixture)
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

    private IServiceProvider Services => fixture.Services;

    private FakeTelegramApi Telegram => fixture.Factory.Telegram;

    // ---- Acceptance: after the deadline the cook gets the kitchen, packing and delivery lists ----

    [Fact]
    public async Task AfterDeadline_CookGetsKitchenPackingAndDeliveryLists()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        await RuleAsync(Services, world.Cook.CookId, BonusType.Gift, 2, """{"text":"Kompot"}""");
        await OrderAsync(fixture, world, "Dilnoza", comment: "Piyozsiz");
        await OrderAsync(fixture, world, "Aziz", payment: "card", lines: [(world.PlovItemId, 1), (world.SaladItemId, 1)]);

        await CloseMenuAsync(Services, world);

        var messages = await CookMessagesAsync(fixture, world.Cook);
        Assert.Equal(3, messages.Count);
        var (kitchen, packing, delivery) = (messages[0], messages[1], messages[2]);
        Assert.StartsWith($"{Today(world, Services)}: deadline xulosasi", kitchen);
        Assert.Contains("Buyurtmalar: 2 ta, jami 82 000 so'm", kitchen); // 35 000 + 47 000: a gift is not money
        Assert.Contains("Oshxona ro'yxati:", kitchen);
        Assert.Contains("Plov × 2", kitchen);
        Assert.Contains("Salat × 1", kitchen);

        Assert.StartsWith("Qadoqlash ro'yxati:", packing);
        Assert.Contains("IT Park", packing);
        Assert.Contains("• Aziz: Plov × 1, Salat × 1; sovg'a: Kompot", packing);
        Assert.Contains("• Dilnoza: Plov × 1; izoh: Piyozsiz; sovg'a: Kompot", packing);

        Assert.StartsWith("Yetkazish ro'yxati:", delivery);
        Assert.Contains("1. IT Park: 2 ta buyurtma", delivery);
        Assert.Contains("Manzil: Mirzo Ulug'bek 1, 3-qavat", delivery);
        Assert.DoesNotContain("3-qavat-qavat", delivery); // the cook typed "3-qavat": not a bare number, shown as typed (D1)
        Assert.Contains($"Mas'ul: {CustomerApi.AddressContactName} {CustomerApi.AddressContactPhone}", delivery);
        Assert.Contains("Naqd yig'iladi: 35 000 so'm", delivery); // only Dilnoza pays cash; Aziz pays by card

        Assert.True(await WithDbAsync(Services, db => db.Events.IgnoreQueryFilters([TenantFilter.Name])
            .AnyAsync(row => row.CookId == world.Cook.CookId && row.Type == EventType.SummarySent, Ct)));
    }

    // ---- Acceptance: threshold 10 → 10 orders deliver free; one cancelled before the deadline → no bonus ----

    [Theory]
    [InlineData(false, 0L)]
    [InlineData(true, 5_000L)]
    public async Task ThresholdTen_TenOrders_FreeDeliveryUnlessOneCancelled(bool cancelOne, long fee)
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        await RuleAsync(Services, world.Cook.CookId, BonusType.FreeDelivery, 10);
        var orders = new List<(SeededCustomer Customer, long OrderId)>();
        for (var i = 0; i < 10; i++)
        {
            orders.Add(await OrderAsync(fixture, world, $"Mijoz {i}"));
        }

        if (cancelOne)
        {
            using var client = fixture.CreateClient(orders[0].Customer.Token);
            using var cancel = await PostAsync(client, $"/api/customer/orders/{orders[0].OrderId}/cancel", new { });
            Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
        }

        await CloseMenuAsync(Services, world);

        using var cook = CookClient(fixture, world.Cook);
        var list = await cook.GetFromJsonAsync<MenuOrdersResponse>($"/api/cook/menus/{world.MenuId}/orders", CustomerApi.Json(Services), Ct);
        var live = list!.Orders.Where(order => order.Status != OrderStatus.Cancelled).ToList();
        Assert.Equal(cancelOne ? 9 : 10, live.Count);
        Assert.All(live, order => Assert.Equal((fee, 30_000 + fee, OrderStatus.Preparing), (order.DeliveryFee, order.Total, order.Status)));
        var applied = await WithDbAsync(Services, db => db.BonusApplications.IgnoreQueryFilters([TenantFilter.Name])
            .CountAsync(row => row.MenuId == world.MenuId, Ct));
        Assert.Equal(cancelOne ? 0 : 10, applied);
        var charges = await LedgerAsync(world, LedgerEntryType.OrderCharge);
        Assert.Equal(live.Select(order => (order.Id, -order.Total)).Order(), charges.Select(entry => (entry.OrderId!.Value, entry.Amount)).Order());
    }

    // ---- Run twice: one close, one summary ----

    [Fact]
    public async Task JobTwiceAtOnce_ThenAgain_ClosesOnceAndSendsOneSummary()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        await RuleAsync(Services, world.Cook.CookId, BonusType.FreeDelivery, 2);
        await OrderAsync(fixture, world, "Dilnoza");
        await OrderAsync(fixture, world, "Aziz");
        await PassDeadlineAsync(Services, world.MenuId);

        var runs = await Task.WhenAll(CloseAsync(Services, world.Cook.CookId), CloseAsync(Services, world.Cook.CookId));
        var again = await CloseAsync(Services, world.Cook.CookId);

        Assert.Single(runs.SelectMany(run => run), attempt => attempt.Closed is not null);
        Assert.Empty(again);
        Assert.Equal(3, (await CookMessagesAsync(fixture, world.Cook)).Count);
        Assert.Equal(2, (await LedgerAsync(world, LedgerEntryType.OrderCharge)).Count);
        Assert.Equal(2, await WithDbAsync(Services, db => db.BonusApplications.IgnoreQueryFilters([TenantFilter.Name])
            .CountAsync(row => row.MenuId == world.MenuId, Ct)));
    }

    [Fact]
    public async Task NoOrders_SummarySaysSo()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);

        await CloseMenuAsync(Services, world);

        var message = Assert.Single(await CookMessagesAsync(fixture, world.Cook));
        Assert.Contains("Buyurtma yo'q.", message);
    }

    // ---- Acceptance: one broken menu does not stop the others; 3 failures in a row alert the owners ----

    [Fact]
    public async Task BrokenMenu_OthersClose_ThirdFailureAlertsOwnersOnce_FixedMenuThenCloses()
    {
        var owner = await ApiSeed.SeedAdminAsync(Services, AdminRole.Owner);
        var broken = await CustomerApi.SeedWorldAsync(Services);
        var healthy = await CustomerApi.SeedWorldAsync(Services);
        var rule = await RuleAsync(Services, broken.Cook.CookId, BonusType.Discount, 1, """{"percent": 0}""");
        await OrderAsync(fixture, broken, "Dilnoza");
        await OrderAsync(fixture, healthy, "Aziz");
        await PassDeadlineAsync(Services, broken.MenuId);
        await PassDeadlineAsync(Services, healthy.MenuId);
        var job = Services.GetRequiredService<CloseDeadlinesJob>();

        var first = await job.RunOnceAsync([broken.Cook.CookId, healthy.Cook.CookId], Ct);
        Assert.Equal(2, first.Count);
        Assert.Equal(healthy.MenuId, Assert.Single(first, attempt => attempt.Closed is not null).MenuId);
        Assert.Equal(broken.MenuId, Assert.Single(first, attempt => attempt.Error is not null).MenuId);
        for (var run = 2; run <= 4; run++)
        {
            Assert.NotNull(Assert.Single(await job.RunOnceAsync([broken.Cook.CookId], Ct)).Error);
        }

        var menu = await MenuAsync(broken.MenuId);
        Assert.Equal((MenuStatus.Open, 4), (menu.Status, menu.CloseFailures));
        Assert.StartsWith("InvalidOperationException", menu.LastCloseError);
        var alerts = (await Outbox.MessagesAsync(fixture.Factory, TelegramUpdates.PlatformBotId(Services), owner.TelegramId))
            .Select(call => call.Field("text")!)
            .Where(text => text.Contains($"Cook {broken.Cook.BotId}", StringComparison.Ordinal))
            .ToList();
        var alert = Assert.Single(alerts);
        Assert.Contains("3 marta ketma-ket yopilmadi", alert);

        await WithDbAsync(Services, db => db.BonusRules.IgnoreQueryFilters([TenantFilter.Name]).Where(row => row.Id == rule)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.Value, """{"percent": 10}"""), Ct));
        Assert.NotNull(Assert.Single(await job.RunOnceAsync([broken.Cook.CookId], Ct)).Closed);
        menu = await MenuAsync(broken.MenuId);
        Assert.Equal((MenuStatus.Closed, 0, (string?)null), (menu.Status, menu.CloseFailures, menu.LastCloseError));
    }

    // ---- "Deadline xulosasi yuborilmadi" → owners ----

    [Fact]
    public async Task SummaryRefusedByTelegram_OwnersAlerted()
    {
        var owner = await ApiSeed.SeedAdminAsync(Services, AdminRole.Owner);
        var world = await CustomerApi.SeedWorldAsync(Services);
        var cookChat = world.Cook.OwnerTelegramId.ToString(CultureInfo.InvariantCulture);
        // The cook blocked both bots: the summary moves from the cook's bot to the platform bot, which refuses too.
        Telegram.Enqueue(world.Cook.BotId, "sendMessage", FakeTelegramResponse.Error(403, "Forbidden: bot was blocked by the user"));
        Telegram.Enqueue(
            TelegramUpdates.PlatformBotId(Services),
            "sendMessage",
            call => call.Field("chat_id") == cookChat,
            FakeTelegramResponse.Error(403, "Forbidden: bot was blocked by the user"));

        await CloseMenuAsync(Services, world);
        await Outbox.DrainedAsync(Services, world.Cook.OwnerTelegramId);

        var alert = await Telegram.WaitForAsync(
            call => call.Method == "sendMessage" && call.Field("chat_id") == owner.TelegramId.ToString(CultureInfo.InvariantCulture)
                && call.Field("text")!.Contains($"Cook {world.Cook.BotId}", StringComparison.Ordinal),
            Wait);
        Assert.Contains("xulosasi oshpazga yuborilmadi", alert.Field("text"));
        Assert.Contains("403", alert.Field("text"));
    }

    [Fact]
    public async Task EverySummaryPartRefused_EachOwnerAlertedOnce()
    {
        var owner = await ApiSeed.SeedAdminAsync(Services, AdminRole.Owner);
        var world = await CustomerApi.SeedWorldAsync(Services);
        await OrderAsync(fixture, world, "Dilnoza"); // with an order the summary is 3 messages
        var cookChat = world.Cook.OwnerTelegramId.ToString(CultureInfo.InvariantCulture);
        var forbidden = FakeTelegramResponse.Error(403, "Forbidden: bot was blocked by the user");
        Telegram.Enqueue(world.Cook.BotId, "sendMessage", forbidden, forbidden, forbidden);
        Telegram.Enqueue(TelegramUpdates.PlatformBotId(Services), "sendMessage", call => call.Field("chat_id") == cookChat, forbidden, forbidden, forbidden);

        await CloseMenuAsync(Services, world);
        await Outbox.DrainedAsync(Services, world.Cook.OwnerTelegramId);

        var parts = await WithDbAsync(Services, db => db.OutboxMessages
            .Where(message => message.ChatId == world.Cook.OwnerTelegramId && message.FailureAlert != null) // not the hint
            .Select(message => message.FailedAt).ToListAsync(Ct));
        Assert.Equal(3, parts.Count);
        Assert.All(parts, failedAt => Assert.NotNull(failedAt)); // every part failed for good
        var alerts = (await Outbox.MessagesAsync(fixture.Factory, TelegramUpdates.PlatformBotId(Services), owner.TelegramId))
            .Select(call => call.Field("text")!)
            .Where(text => text.Contains($"Cook {world.Cook.BotId}", StringComparison.Ordinal))
            .ToList();
        var alert = Assert.Single(alerts);
        Assert.Contains("xulosasi oshpazga yuborilmadi", alert);
    }

    // ---- "Qabulni hozir yopish" closes at once ----

    [Fact]
    public async Task CloseNow_ClosesAtOnceWithSummary()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        await OrderAsync(fixture, world, "Dilnoza");
        using var cook = CookClient(fixture, world.Cook);

        using var response = await PostAsync(cook, $"/api/cook/menus/{world.MenuId}/close-now", new { });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var menu = (await response.Content.ReadFromJsonAsync<MenuResponse>(CustomerApi.Json(Services), Ct))!;
        Assert.Equal(MenuStatus.Closed, menu.Status);
        Assert.Equal(3, (await CookMessagesAsync(fixture, world.Cook)).Count);
        Assert.Single(await LedgerAsync(world, LedgerEntryType.OrderCharge));
        Assert.Empty(await CloseAsync(Services, world.Cook.CookId)); // nothing left for the job
    }

    // ---- The group post: "Qabul yopildi", no button ----

    [Fact]
    public async Task Closed_PostEditedToClosedWithoutButton()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var chatId = await WithDbAsync(Services, db => db.TgGroups.IgnoreQueryFilters([TenantFilter.Name])
            .Where(group => group.Id == world.GroupId).Select(group => group.ChatId).SingleAsync(Ct));
        await WithDbAsync(Services, async db =>
        {
            db.MenuPosts.Add(new MenuPost
            {
                CookId = world.Cook.CookId, MenuId = world.MenuId, GroupId = world.GroupId, Status = MenuPostStatus.Posted,
                MessageId = 77, PostedAt = DateTimeOffset.UtcNow, LastText = "old", HasPhoto = false,
            });
            return await db.SaveChangesAsync(Ct);
        });

        await CloseMenuAsync(Services, world);

        var chat = chatId.ToString(CultureInfo.InvariantCulture);
        var edit = await Telegram.WaitForAsync(
            call => call.BotId == world.Cook.BotId && call.Method == "editMessageText" && call.Field("chat_id") == chat
                && call.Field("text")!.Contains("Qabul yopildi.", StringComparison.Ordinal),
            Wait);
        Assert.Null(edit.Field("reply_markup"));
        var deadline = DateTimeOffset.UtcNow + Wait;
        MenuPost row;
        do
        {
            await Task.Delay(100, Ct);
            row = await WithDbAsync(Services, db => db.MenuPosts.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
                .SingleAsync(post => post.MenuId == world.MenuId, Ct));
        }
        while (row.ClosedShownAt is null && DateTimeOffset.UtcNow < deadline);

        Assert.NotNull(row.ClosedShownAt);
    }

    private Task<DailyMenu> MenuAsync(long menuId) =>
        WithDbAsync(Services, db => db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking().SingleAsync(menu => menu.Id == menuId, Ct));

    private Task<List<LedgerEntry>> LedgerAsync(CustomerWorld world, LedgerEntryType type) =>
        WithDbAsync(Services, db => db.LedgerEntries.IgnoreQueryFilters([TenantFilter.Name, CustomerFilter.Name]).AsNoTracking()
            .Where(entry => entry.CookId == world.Cook.CookId && entry.Type == type).ToListAsync(Ct));
}
