using System.Globalization;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Cooks;
using Preppa.Api.Deadlines;
using Preppa.Api.Tests.Customers;
using Preppa.Api.Tests.Telegram;
using Preppa.Domain.Menus;
using Preppa.Infrastructure.Persistence.Tenancy;
using static Preppa.Api.Tests.Deadlines.DeadlineWorld;

namespace Preppa.Api.Tests.Deadlines;

/// <summary>
/// DeadlineReminders (30 minutes: the cook; 15 minutes: customers who asked for it), the cook's <c>/today</c> and
/// <c>/summary</c> (in the cook's own bot; the platform bot points there, or answers itself before the cook pressed
/// Start), and the "each new order" note (step 7).
/// </summary>
public sealed class RemindersAndCommandsTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    private DeadlineRemindersJob Reminders => Services.GetRequiredService<DeadlineRemindersJob>();

    [Fact]
    public async Task ThirtyMinutesLeft_CookGetsCurrentStateOnce_CustomersNotYet()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var (customer, _) = await OrderAsync(fixture, world, "Dilnoza");
        var waiting = await CustomerApi.CustomerAsync(Services, world, firstName: "Aziz", canMessage: true);
        await RemindersOnAsync(waiting.ProfileId!.Value);
        await SetDeadlineAsync(Services, world.MenuId, DateTimeOffset.UtcNow.AddMinutes(25));

        await Reminders.RunOnceAsync([world.Cook.CookId], Ct);
        await Reminders.RunOnceAsync([world.Cook.CookId], Ct);

        var message = Assert.Single(await CookMessagesAsync(fixture, world.Cook));
        Assert.Contains("30 daqiqa qoldi. Hozircha 1 ta buyurtma, jami 35 000 so'm.", message);
        Assert.EndsWith("IT Park: 1 ta buyurtma", message);
        Assert.Empty(await Outbox.MessagesAsync(fixture.Factory, world.Cook.BotId, waiting.TelegramId));
        Assert.Empty(await Outbox.MessagesAsync(fixture.Factory, world.Cook.BotId, customer.TelegramId));
    }

    [Fact]
    public async Task FifteenMinutesLeft_OnlyCustomersWhoAskedAndHaveNoOrder_Once_EvenWithTwoRunsAtOnce()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var waiting = await CustomerApi.CustomerAsync(Services, world, firstName: "Aziz", canMessage: true);
        var notAsked = await CustomerApi.CustomerAsync(Services, world, firstName: "Bobur", canMessage: true);
        var blocked = await CustomerApi.CustomerAsync(Services, world, firstName: "Gulnora", canMessage: false);
        var (ordered, _) = await OrderAsync(fixture, world, "Dilnoza", canMessage: true);
        foreach (var profile in new[] { waiting.ProfileId, blocked.ProfileId, ordered.ProfileId })
        {
            await RemindersOnAsync(profile!.Value);
        }

        var ordersBefore = (await Outbox.MessagesAsync(fixture.Factory, world.Cook.BotId, ordered.TelegramId)).Count;
        await SetDeadlineAsync(Services, world.MenuId, DateTimeOffset.UtcNow.AddMinutes(10));

        await Task.WhenAll(Reminders.RunOnceAsync([world.Cook.CookId], Ct), Reminders.RunOnceAsync([world.Cook.CookId], Ct));
        await Reminders.RunOnceAsync([world.Cook.CookId], Ct);

        var reminder = Assert.Single(await Outbox.MessagesAsync(fixture.Factory, world.Cook.BotId, waiting.TelegramId));
        Assert.Contains("buyurtma qabuli", reminder.Field("text"));
        Assert.Contains("15 daqiqa qoldi", reminder.Field("text"));
        Assert.Contains($"?b={world.Cook.BotId}", reminder.Json("reply_markup")!["inline_keyboard"]![0]![0]!["web_app"]!["url"]!.GetValue<string>());
        Assert.Empty(await Outbox.MessagesAsync(fixture.Factory, world.Cook.BotId, notAsked.TelegramId));
        Assert.Empty(await Outbox.MessagesAsync(fixture.Factory, world.Cook.BotId, blocked.TelegramId));
        Assert.Equal(ordersBefore, (await Outbox.MessagesAsync(fixture.Factory, world.Cook.BotId, ordered.TelegramId)).Count);
        Assert.Single(await CookMessagesAsync(fixture, world.Cook)); // the 30-minute state, once
    }

    [Fact]
    public async Task Reminders_ExpireWithTheDeadline_SoALateOneIsNotSent()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var waiting = await CustomerApi.CustomerAsync(Services, world, firstName: "Aziz", canMessage: true);
        await RemindersOnAsync(waiting.ProfileId!.Value);
        await SetDeadlineAsync(Services, world.MenuId, DateTimeOffset.UtcNow.AddMinutes(10));

        await Reminders.RunOnceAsync([world.Cook.CookId], Ct);

        var deadline = await WithDbAsync(Services, db => db.DailyMenus.IgnoreQueryFilters().Where(menu => menu.Id == world.MenuId).Select(menu => menu.DeadlineAt).SingleAsync(Ct));
        var expiries = await WithDbAsync(Services, db => db.OutboxMessages.AsNoTracking()
            .Where(row => row.ChatId == waiting.TelegramId || row.ChatId == world.Cook.OwnerTelegramId).Select(row => row.ExpiresAt).ToListAsync(Ct));
        Assert.Equal([deadline, deadline], expiries);
    }

    [Fact]
    public async Task ClosedOrFarMenus_NoReminders()
    {
        var world = await CustomerApi.SeedWorldAsync(Services); // deadline in 2 hours
        await Reminders.RunOnceAsync([world.Cook.CookId], Ct);
        await CloseMenuAsync(Services, world);
        var afterClose = (await CookMessagesAsync(fixture, world.Cook)).Count;

        await Reminders.RunOnceAsync([world.Cook.CookId], Ct);

        Assert.Equal(1, afterClose); // only the summary ("Buyurtma yo'q."): no 30-minute state for a far deadline
        Assert.Equal(afterClose, (await CookMessagesAsync(fixture, world.Cook)).Count);
    }

    // ---- /today and /summary (platform bot, the cook only) ----

    [Fact]
    public async Task Today_CookGetsShortState()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        await OrderAsync(fixture, world, "Dilnoza");

        await CookCommandAsync(world.Cook, "/today");

        var message = Assert.Single(await CookMessagesAsync(fixture, world.Cook));
        Assert.StartsWith($"{Today(world, Services)}: qabul ochiq, ", message);
        Assert.Contains("Buyurtmalar: 1 ta, jami 35 000 so'm.", message);
        Assert.EndsWith("IT Park: 1 ta buyurtma", message);
    }

    [Fact]
    public async Task Summary_BeforeDeadlineCurrentState_AfterCloseFinal()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        await OrderAsync(fixture, world, "Dilnoza");

        await CookCommandAsync(world.Cook, "/summary");
        var current = await CookMessagesAsync(fixture, world.Cook);
        await CloseMenuAsync(Services, world);
        var closed = await CookMessagesAsync(fixture, world.Cook);

        Assert.Equal(3, current.Count);
        Assert.StartsWith($"{Today(world, Services)}: joriy holat (qabul hali yopilmagan)", current[0]);
        Assert.StartsWith($"{Today(world, Services)}: deadline xulosasi", closed[3]);
    }

    [Fact]
    public async Task TodayAndSummary_FromSomeoneElse_NoCookData()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        await OrderAsync(fixture, world, "Dilnoza");
        var stranger = Seed.ApiSeed.NextTelegramId();

        await CommandAsync(stranger, "/today");
        await CommandAsync(stranger, "/summary");

        var texts = (await Outbox.MessagesAsync(fixture.Factory, TelegramUpdates.PlatformBotId(Services), stranger)).Select(call => call.Field("text")!);
        Assert.DoesNotContain(texts, text => text.Contains("Buyurtmalar", StringComparison.Ordinal) || text.Contains("IT Park", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PlatformToday_CookWithOwnBot_ToldWhereItMoved()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        await OrderAsync(fixture, world, "Dilnoza");

        await CommandAsync(world.Cook.OwnerTelegramId, "/today");

        var call = Assert.Single(await Outbox.MessagesAsync(fixture.Factory, TelegramUpdates.PlatformBotId(Services), world.Cook.OwnerTelegramId));
        Assert.StartsWith("Bu endi botingizda: @", call.Field("text"), StringComparison.Ordinal);
        Assert.Contains("?start=cook", call.Field("reply_markup"), StringComparison.Ordinal);
        Assert.Empty(await CookMessagesAsync(fixture, world.Cook));
    }

    [Fact]
    public async Task PlatformToday_CookHasNotPressedStart_GetsStateThenHint()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        await OrderAsync(fixture, world, "Dilnoza");
        await WithDbAsync(Services, db => db.CookBots.IgnoreQueryFilters([TenantFilter.Name])
            .Where(bot => bot.BotId == world.Cook.BotId)
            .ExecuteUpdateAsync(set => set.SetProperty(bot => bot.CookChatAccess, false), Ct));

        await CommandAsync(world.Cook.OwnerTelegramId, "/today");

        var texts = (await Outbox.MessagesAsync(fixture.Factory, TelegramUpdates.PlatformBotId(Services), world.Cook.OwnerTelegramId))
            .Select(call => call.Field("text")!).ToList();
        Assert.Equal(2, texts.Count);
        Assert.Contains("Buyurtmalar: 1 ta, jami 35 000 so'm.", texts[0]);
        Assert.StartsWith("Xabarlar endi @", texts[1], StringComparison.Ordinal);
        Assert.Empty(await CookMessagesAsync(fixture, world.Cook));
    }

    [Fact]
    public async Task NoMenuToday_CookToldSo()
    {
        var cook = await Seed.ApiSeed.SeedCookAsync(Services);

        await CookCommandAsync(cook, "/today");

        Assert.Equal(["Bugun menyu yo'q."], await CookMessagesAsync(fixture, cook));
    }

    // ---- /today and /summary: other days still taking orders ----

    [Fact]
    public async Task Today_AlsoListsOtherDaysTakingOrders_NotDrafts()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var tomorrow = await MenuDays.AddAsync(Services, world, MenuDays.Day(1), MenuStatus.Open);
        await MenuDays.AddAsync(Services, world, MenuDays.Day(2), MenuStatus.Draft);
        await OrderOnAsync(world, tomorrow);

        await CookCommandAsync(world.Cook, "/today");

        var message = Assert.Single(await CookMessagesAsync(fixture, world.Cook));
        Assert.StartsWith($"{Today(world, Services)}: qabul ochiq, ", message);
        Assert.EndsWith(
            $"\n\nQabul ochiq boshqa kunlar:\n{CookNotifications.Date(MenuDays.Day(1))}: qabul ochiq, 11:00 gacha. Buyurtmalar: 1 ta, jami 35 000 so'm.",
            message);
        Assert.DoesNotContain(CookNotifications.Date(MenuDays.Day(2)), message);
    }

    [Fact]
    public async Task NoMenuToday_ButTomorrowOpen_CookToldBoth()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        await MenuDays.SetStatusAsync(Services, world.MenuId, MenuStatus.Cancelled);
        await MenuDays.AddAsync(Services, world, MenuDays.Day(1), MenuStatus.Open);

        await CookCommandAsync(world.Cook, "/today");
        await CookCommandAsync(world.Cook, "/summary");

        var tomorrowLine = $"{CookNotifications.Date(MenuDays.Day(1))}: qabul ochiq, 11:00 gacha. Buyurtmalar: 0 ta, jami 0 so'm.";
        Assert.Equal(
            [$"Bugun menyu yo'q.\n\nQabul ochiq boshqa kunlar:\n{tomorrowLine}", $"Bugun menyu yo'q.\n\nQabul ochiq boshqa kunlar:\n{tomorrowLine}"],
            await CookMessagesAsync(fixture, world.Cook));
    }

    [Fact]
    public async Task Summary_AfterTodaysSummary_ListsOtherDaysTakingOrders()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var tomorrow = await MenuDays.AddAsync(Services, world, MenuDays.Day(1), MenuStatus.Open);
        await OrderOnAsync(world, tomorrow);

        await CookCommandAsync(world.Cook, "/summary");

        var messages = await CookMessagesAsync(fixture, world.Cook);
        Assert.StartsWith($"{Today(world, Services)}: joriy holat (qabul hali yopilmagan)", messages[0]);
        Assert.Equal(
            $"Qabul ochiq boshqa kunlar:\n{CookNotifications.Date(MenuDays.Day(1))}: qabul ochiq, 11:00 gacha. Buyurtmalar: 1 ta, jami 35 000 so'm.",
            messages[^1]);
    }

    private async Task OrderOnAsync(CustomerWorld world, (long MenuId, long PlovItemId) menu)
    {
        var customer = await CustomerApi.CustomerAsync(Services, world);
        using var client = fixture.CreateClient(customer.Token);
        using var placed = await CustomerApi.PlaceAsync(client, menu.MenuId, CustomerApi.OrderBody(lines: [(menu.PlovItemId, 1)]));
        Assert.Equal(System.Net.HttpStatusCode.Created, placed.StatusCode);
    }

    // ---- "Yangi buyurtma" for cooks who asked for each order ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NewCustomerOrder_CookToldOnlyWhenAsked(bool notifyEachOrder)
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        using var cook = CookClient(fixture, world.Cook);
        var settings = (await cook.GetFromJsonAsync<CookSettingsResponse>("/api/cook/settings", CustomerApi.Json(Services), Ct))!;
        using (var put = await cook.PutAsJsonAsync("/api/cook/settings", new
        {
            workDays = settings.WorkDays, language = "uz", notifyEachOrder,
        }, CustomerApi.Json(Services), Ct))
        {
            Assert.True(put.IsSuccessStatusCode);
            Assert.Equal(notifyEachOrder, (await put.Content.ReadFromJsonAsync<CookSettingsResponse>(CustomerApi.Json(Services), Ct))!.NotifyEachOrder);
        }

        await OrderAsync(fixture, world, "Dilnoza", comment: null, lines: [(world.PlovItemId, 2)]);

        var messages = await CookMessagesAsync(fixture, world.Cook);
        if (notifyEachOrder)
        {
            Assert.Equal(["Yangi buyurtma: Dilnoza, IT Park: Plov × 2. Jami 65 000 so'm."], messages);
        }
        else
        {
            Assert.Empty(messages);
        }
    }

    /// <summary>
    /// A customer can order for a later day now: the per-order message says which day it is for, so "Yangi buyurtma"
    /// is not taken for today's order. An order on today's menu keeps the text as it was.
    /// </summary>
    [Fact]
    public async Task NewCustomerOrder_OnALaterDay_SaysWhichDay()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        using var cook = CookClient(fixture, world.Cook);
        var settings = (await cook.GetFromJsonAsync<CookSettingsResponse>("/api/cook/settings", CustomerApi.Json(Services), Ct))!;
        using (var put = await cook.PutAsJsonAsync("/api/cook/settings", new { workDays = settings.WorkDays, language = "uz", notifyEachOrder = true }, CustomerApi.Json(Services), Ct))
        {
            Assert.True(put.IsSuccessStatusCode);
        }

        var tomorrow = await MenuDays.AddAsync(Services, world, MenuDays.Day(1), MenuStatus.Open);
        var customer = await CustomerApi.CustomerAsync(Services, world, firstName: "Dilnoza");
        using (var client = fixture.CreateClient(customer.Token))
        using (var placed = await CustomerApi.PlaceAsync(client, tomorrow.MenuId, CustomerApi.OrderBody(lines: [(tomorrow.PlovItemId, 1)])))
        {
            Assert.Equal(System.Net.HttpStatusCode.Created, placed.StatusCode);
        }

        Assert.Equal(
            [$"Yangi buyurtma: Dilnoza, IT Park: Plov × 1. Jami 35 000 so'm. ({CookNotifications.Date(MenuDays.Day(1))})"],
            await CookMessagesAsync(fixture, world.Cook));
    }

    private async Task CookCommandAsync(Seed.SeededCook cook, string text)
    {
        using var client = fixture.CreateClient();
        using var response = await TelegramUpdates.PostAsync(
            client, cook.BotId, cook.WebhookSecret, TelegramUpdates.Text(TelegramUpdates.User(cook.OwnerTelegramId), text), Ct);
        response.EnsureSuccessStatusCode();
    }

    private async Task CommandAsync(long telegramId, string text)
    {
        using var client = fixture.CreateClient();
        using var response = await TelegramUpdates.PostAsync(
            client,
            TelegramUpdates.PlatformBotId(Services),
            TelegramUpdates.PlatformSecret(Services),
            TelegramUpdates.Text(TelegramUpdates.User(telegramId), text),
            Ct);
        response.EnsureSuccessStatusCode();
    }

    private Task RemindersOnAsync(long profileId) =>
        WithDbAsync(Services, db => db.CookCustomers.IgnoreQueryFilters([TenantFilter.Name, CustomerFilter.Name])
            .Where(profile => profile.Id == profileId)
            .ExecuteUpdateAsync(set => set.SetProperty(profile => profile.RemindersEnabled, true), Ct));
}
