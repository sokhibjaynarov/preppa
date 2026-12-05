using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Oshpazim.Api.Debts;
using Oshpazim.Api.Tests.Customers;
using Oshpazim.Api.Tests.Telegram;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using static Oshpazim.Api.Tests.Deadlines.DeadlineWorld;

namespace Oshpazim.Api.Tests.Deadlines;

/// <summary>
/// DebtReminders (step 10): Friday 16:00 Tashkent, customers with a debt get one reminder a week from the cook's bot
/// (the same amount as their "Qarzim", the cook's card), only where the cook turned it on and the bot may write. A
/// customer may turn it off for themselves in the Mini App profile (step 15, D4); the text says where.
/// </summary>
public sealed class DebtRemindersTests(ApiPostgresFixture fixture)
{
    /// <summary>Friday 2026-12-11 16:00 Tashkent.</summary>
    private static readonly DateTimeOffset Friday = new(2026, 12, 11, 11, 0, 0, TimeSpan.Zero);

    private const string Card = "8600 1234 5678 9012";

    /// <summary>Where to turn it off: the Mini App's "Profil" tab ("Профиль" in Russian).</summary>
    private const string HintUz = "Bu eslatmani Mini App → Profil'da o'chirishingiz mumkin.";

    private const string HintRu = "Отключить это напоминание можно в Mini App → Профиль.";

    private IServiceProvider Services => fixture.Services;

    private DebtRemindersJob Job(DateTimeOffset now) =>
        new(Services.GetRequiredService<IServiceScopeFactory>(), new ManualTimeProvider(now), NullLogger<DebtRemindersJob>.Instance);

    [Fact]
    public async Task Friday_DebtorGetsOneReminder_WithTheQarzimAmountAndCard_EvenRunTwiceAndAtOnce()
    {
        var world = await WorldAsync();
        var (dilnoza, _) = await OrderAsync(fixture, world, "Dilnoza", canMessage: true);
        var (ivan, _) = await OrderAsync(fixture, world, "Ivan", canMessage: true);
        await LanguageAsync(ivan.UserId, Language.Ru);
        await CloseMenuAsync(Services, world);

        await Task.WhenAll(Job(Friday).RunOnceAsync([world.Cook.CookId], Ct), Job(Friday.AddMinutes(1)).RunOnceAsync([world.Cook.CookId], Ct));
        await Job(Friday.AddHours(2)).RunOnceAsync([world.Cook.CookId], Ct);

        var reminder = Assert.Single(await RemindersAsync(world, dilnoza.TelegramId));
        Assert.Equal($"Cook {world.Cook.BotId}: eslatma. Qarzingiz 35 000 so'm.\n\nTo'lov uchun: {Card} (Malika)\n\n{HintUz}", reminder);
        using var customerClient = fixture.CreateClient(dilnoza.Token);
        Assert.Equal(35_000, (await CustomerApi.GetAsync<BalanceView>(Services, customerClient, "/api/customer/balance")).Debt);

        var russian = Assert.Single(await MessagesAsync(world, ivan.TelegramId, "напоминание"));
        Assert.Equal($"Cook {world.Cook.BotId}: напоминание. Ваш долг 35 000 сум.\n\nДля оплаты: {Card} (Malika)\n\n{HintRu}", russian);
        Assert.Equal(2, await WithDbAsync(Services, db => db.DebtNotices.IgnoreQueryFilters([TenantFilter.Name])
            .CountAsync(notice => notice.CookId == world.Cook.CookId && notice.Kind == DebtNoticeKind.Weekly && notice.NoticeKey == "2026-12-07", Ct)));
    }

    [Fact]
    public async Task NoDebt_CannotMessage_PhoneOnly_Deleted_GetNothing()
    {
        var world = await WorldAsync();
        var clean = await CustomerApi.CustomerAsync(Services, world, firstName: "Anvar", canMessage: true);
        var (blocked, _) = await OrderAsync(fixture, world, "Bobur", canMessage: false);
        var (phone, _) = await OrderAsync(fixture, world, "Gulnora", canMessage: true);
        var (deleted, _) = await OrderAsync(fixture, world, "Jasur", canMessage: true);
        await CloseMenuAsync(Services, world);
        await WithDbAsync(Services, async db =>
        {
            await db.Users.IgnoreQueryFilters().Where(user => user.Id == phone.UserId).ExecuteUpdateAsync(set => set.SetProperty(user => user.TelegramUserId, (long?)null), Ct);
            return await db.Users.IgnoreQueryFilters().Where(user => user.Id == deleted.UserId).ExecuteUpdateAsync(set => set.SetProperty(user => user.DeletedAt, DateTimeOffset.UtcNow), Ct);
        });

        await Job(Friday).RunOnceAsync([world.Cook.CookId], Ct);

        foreach (var customer in new[] { clean, blocked, phone, deleted })
        {
            Assert.Empty(await RemindersAsync(world, customer.TelegramId));
        }

        Assert.Equal(0, await NoticesAsync(world));
    }

    [Fact]
    public async Task CookTurnedItOff_NoReminders()
    {
        var world = await WorldAsync(enabled: false);
        var (dilnoza, _) = await OrderAsync(fixture, world, "Dilnoza", canMessage: true);
        await CloseMenuAsync(Services, world);

        await Job(Friday).RunOnceAsync([world.Cook.CookId], Ct);

        Assert.Empty(await RemindersAsync(world, dilnoza.TelegramId));
    }

    [Fact]
    public async Task CustomerTurnedItOff_GetsNoReminderAndNoNotice_AnotherCustomerDoes()
    {
        var world = await WorldAsync();
        var (dilnoza, _) = await OrderAsync(fixture, world, "Dilnoza", canMessage: true);
        var (bobur, _) = await OrderAsync(fixture, world, "Bobur", canMessage: true);
        using (var client = fixture.CreateClient(bobur.Token))
        using (var off = await client.PatchAsJsonAsync("/api/customer/profile", new { debtRemindersEnabled = false }, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        }

        await CloseMenuAsync(Services, world);

        await Job(Friday).RunOnceAsync([world.Cook.CookId], Ct);

        Assert.Single(await RemindersAsync(world, dilnoza.TelegramId));
        Assert.Empty(await RemindersAsync(world, bobur.TelegramId));
        Assert.Equal(1, await NoticesAsync(world));
    }

    [Fact]
    public async Task NoActiveBot_NothingAndNoNotice_SentOnceTheBotIsBack()
    {
        var world = await WorldAsync();
        var (dilnoza, _) = await OrderAsync(fixture, world, "Dilnoza", canMessage: true);
        await CloseMenuAsync(Services, world);
        await BotStatusAsync(world, CookBotStatus.TokenRevoked);

        await Job(Friday).RunOnceAsync([world.Cook.CookId], Ct);
        Assert.Equal(0, await NoticesAsync(world));

        await BotStatusAsync(world, CookBotStatus.Active);
        await Job(Friday.AddMinutes(30)).RunOnceAsync([world.Cook.CookId], Ct);
        Assert.Single(await RemindersAsync(world, dilnoza.TelegramId));
    }

    [Fact]
    public async Task OutsideTheFridayWindow_Nothing_NextWeekAgain()
    {
        var world = await WorldAsync();
        var (dilnoza, _) = await OrderAsync(fixture, world, "Dilnoza", canMessage: true);
        await CloseMenuAsync(Services, world);

        await Job(Friday.AddHours(-1)).RunOnceAsync([world.Cook.CookId], Ct); // Friday 15:00
        await Job(Friday.AddHours(4)).RunOnceAsync([world.Cook.CookId], Ct); // Friday 20:00
        await Job(Friday.AddHours(17)).RunOnceAsync([world.Cook.CookId], Ct); // a late run on Saturday morning
        Assert.Empty(await RemindersAsync(world, dilnoza.TelegramId));

        await Job(Friday.AddMinutes(5)).RunOnceAsync([world.Cook.CookId], Ct);
        await Job(Friday.AddDays(7)).RunOnceAsync([world.Cook.CookId], Ct);
        Assert.Equal(2, (await RemindersAsync(world, dilnoza.TelegramId)).Count);
    }

    [Fact]
    public async Task AnotherCooksCustomers_AreNotTouched()
    {
        var world = await WorldAsync();
        var other = await WorldAsync();
        var (mine, _) = await OrderAsync(fixture, world, "Dilnoza", canMessage: true);
        var (theirs, _) = await OrderAsync(fixture, other, "Aziz", canMessage: true);
        await CloseMenuAsync(Services, world);
        await CloseMenuAsync(Services, other);

        await Job(Friday).RunOnceAsync([world.Cook.CookId], Ct);

        Assert.Single(await RemindersAsync(world, mine.TelegramId));
        Assert.Empty(await RemindersAsync(other, theirs.TelegramId));
    }

    private async Task<CustomerWorld> WorldAsync(bool enabled = true)
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        await WithDbAsync(Services, db => db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).Where(cook => cook.Id == world.Cook.CookId)
            .ExecuteUpdateAsync(set => set
                .SetProperty(cook => cook.DebtRemindersEnabled, enabled)
                .SetProperty(cook => cook.PaymentDetails, $$"""{"card_number":"{{Card}}","card_holder":"Malika"}"""), Ct));
        return world;
    }

    private Task<int> LanguageAsync(long userId, Language language) =>
        WithDbAsync(Services, db => db.Users.IgnoreQueryFilters().Where(user => user.Id == userId).ExecuteUpdateAsync(set => set.SetProperty(user => user.Language, language), Ct));

    private Task<int> BotStatusAsync(CustomerWorld world, CookBotStatus status) =>
        WithDbAsync(Services, db => db.CookBots.IgnoreQueryFilters([TenantFilter.Name]).Where(bot => bot.CookId == world.Cook.CookId)
            .ExecuteUpdateAsync(set => set.SetProperty(bot => bot.Status, status), Ct));

    private Task<int> NoticesAsync(CustomerWorld world) =>
        WithDbAsync(Services, db => db.DebtNotices.IgnoreQueryFilters([TenantFilter.Name]).CountAsync(notice => notice.CookId == world.Cook.CookId, Ct));

    private Task<List<string>> RemindersAsync(CustomerWorld world, long chatId) => MessagesAsync(world, chatId, "eslatma");

    private async Task<List<string>> MessagesAsync(CustomerWorld world, long chatId, string marker) =>
        [.. (await Outbox.MessagesAsync(fixture.Factory, world.Cook.BotId, chatId)).Select(call => call.Field("text") ?? "").Where(text => text.Contains(marker, StringComparison.Ordinal))];

    private sealed record BalanceView(long Debt);
}
