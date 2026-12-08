using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Cooks;
using Oshpazim.Domain;
using Oshpazim.Domain.Bonuses;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Tests.Cooks;

public sealed class SettingsTodayStartTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => CookApi.Ct;

    // ---- Settings ----

    [Fact]
    public async Task Settings_PutThenGet()
    {
        using var api = await CookApi.CreateAsync(fixture);

        var saved = await api.PutAsync<CookSettingsResponse>("/api/cook/settings", new
        {
            workDays = new[] { 1, 2, 3, 4, 5, 6 },
            defaultDeadline = "10:30",
            defaultDeliveryFrom = "12:00",
            defaultDeliveryTo = "13:00",
            cardNumber = "8600 1234 5678 9012",
            cardHolder = "Malika Karimova",
            language = "ru",
            defaultDeliveryFee = 7_000,
        });

        var read = await api.GetAsync<CookSettingsResponse>("/api/cook/settings");
        Assert.Equal(saved with { WorkDays = read.WorkDays }, read); // arrays compare by reference
        Assert.Equal([1, 2, 3, 4, 5, 6], read.WorkDays);
        Assert.Equal((new TimeOnly(10, 30), new TimeOnly(12, 0), new TimeOnly(13, 0)), (read.DefaultDeadline, read.DefaultDeliveryFrom, read.DefaultDeliveryTo));
        Assert.Equal(("8600123456789012", "Malika Karimova"), (read.CardNumber, read.CardHolder));
        Assert.Equal(Language.Ru, read.Language);
        Assert.Equal(7_000, read.DefaultDeliveryFee);
        Assert.Equal(CookStatus.Trial, read.Subscription.Status);
        Assert.Equal($"cook_{api.Cook.BotId}_bot", read.Bot!.Username);
    }

    /// <summary>Step 18: the cook may pick English for the panel and the bot.</summary>
    [Fact]
    public async Task Settings_LanguageEnglish()
    {
        using var api = await CookApi.CreateAsync(fixture);

        await api.PutAsync<CookSettingsResponse>("/api/cook/settings", new { workDays = new[] { 1, 2, 3, 4, 5 }, language = "en" });

        Assert.Equal(Language.En, (await api.GetAsync<CookSettingsResponse>("/api/cook/settings")).Language);
    }

    [Theory]
    [InlineData(new[] { 0 }, "8600123456789012")]
    [InlineData(new[] { 1, 1 }, "8600123456789012")]
    [InlineData(new[] { 1 }, "8600 1234")]
    public async Task Settings_Invalid_Returns400(int[] workDays, string cardNumber)
    {
        using var api = await CookApi.CreateAsync(fixture);

        using var response = await api.Client.PutAsJsonAsync("/api/cook/settings", new { workDays, cardNumber, language = "uz" }, CookApi.Json, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    /// <summary>The fee for delivering to a personal address (SPEC "Manzillar va xarita"): whole so'm, not negative.</summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(1_000_001)]
    public async Task Settings_DefaultDeliveryFeeOutOfRange_Returns400(long defaultDeliveryFee)
    {
        using var api = await CookApi.CreateAsync(fixture);

        using var response = await api.Client.PutAsJsonAsync(
            "/api/cook/settings", new { workDays = new[] { 1 }, language = "uz", defaultDeliveryFee }, CookApi.Json, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CookPhoto_UploadReplacesAndIsServedFromR2()
    {
        using var api = await CookApi.CreateAsync(fixture);

        using var first = await api.UploadAsync("/api/cook/photo", CookApi.Jpeg(1200, 1200));
        var firstUrl = (await first.Content.ReadFromJsonAsync<CookSettingsResponse>(CookApi.Json, Ct))!.PhotoUrl;
        using var second = await api.UploadAsync("/api/cook/photo", CookApi.Jpeg(900, 1200));
        var secondUrl = (await second.Content.ReadFromJsonAsync<CookSettingsResponse>(CookApi.Json, Ct))!.PhotoUrl;

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.StartsWith($"{ApiFactory.ImageBaseUrl}/cooks/{api.Cook.CookId}/photo/", secondUrl);
        Assert.NotEqual(firstUrl, secondUrl);
        Assert.False(fixture.Factory.Images.Objects.ContainsKey(DishEndpointsTests.KeyOf(firstUrl)));
        Assert.Equal(secondUrl, (await api.GetAsync<CookSettingsResponse>("/api/cook/settings")).PhotoUrl);
    }

    // ---- Today ----

    [Fact]
    public async Task Today_ShowsMenuOrderTotalsAndAddressBonusProgress()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var address = await api.PostAsync<AddressResponse>("/api/cook/addresses", new { name = "IT Park", lat = 41.3111, lng = 69.2797, deliveryFee = 5_000 });
        await api.PostAsync<BonusRuleResponse>("/api/cook/bonus-rules", new { addressId = address.Id, type = "free_delivery", threshold = 3 });
        await api.PostAsync<BonusRuleResponse>("/api/cook/bonus-rules", new { type = "gift", threshold = 1, giftText = "Kompot" });
        var today = TashkentTime.Today(DateTimeOffset.UtcNow);
        Assert.SkipWhen(TashkentTime.TimeOfDay(DateTimeOffset.UtcNow) > new TimeOnly(23, 50), "Too close to midnight in Tashkent.");
        var dish = await MenuEndpointsTests.DishAsync(api, "Plov", 30_000);
        var draft = await api.PostAsync<MenuResponse>("/api/cook/menus", MenuEndpointsTests.MenuBodyAt(today, "23:59", null, null, (dish.Id, 30_000, null)));
        var menu = await api.PostAsync<MenuResponse>($"/api/cook/menus/{draft.Id}/publish", new { groupIds = Array.Empty<long>() });
        foreach (var phone in new[] { "90 300 00 01", "90 300 00 02" })
        {
            var customer = await api.PostAsync<CookCustomerResponse>("/api/cook/customers", new { name = "Mijoz", phone, addressId = address.Id });
            await api.PostAsync<PlacedOrderResponse>($"/api/cook/menus/{menu.Id}/orders", new
            {
                clientRequestId = Guid.NewGuid(), cookCustomerId = customer.Id, items = new[] { new { menuItemId = menu.Items[0].Id, qty = 1 } }, paymentMethod = "cash",
            });
        }

        var result = await api.GetAsync<TodayResponse>("/api/cook/today");

        Assert.Equal(today, result.Date);
        Assert.Equal(menu.Id, result.Menu!.Id);
        Assert.Equal((2, 70_000L), (result.Orders, result.Total));
        var progress = Assert.Single(result.Addresses);
        Assert.Equal((address.Id, 2), (progress.AddressId, progress.Orders));
        var free = Assert.Single(progress.Bonuses, bonus => bonus.Type == BonusType.FreeDelivery);
        Assert.Equal((3, false, 1), (free.Threshold, free.Reached, free.Remaining));
        var gift = Assert.Single(progress.Bonuses, bonus => bonus.Type == BonusType.Gift);
        Assert.Equal((true, 0), (gift.Reached, gift.Remaining));
    }

    [Fact]
    public async Task Today_WithoutMenu_HasNoMenu()
    {
        using var api = await CookApi.CreateAsync(fixture);

        var result = await api.GetAsync<TodayResponse>("/api/cook/today");

        Assert.Null(result.Menu);
        Assert.Equal((0, 0L), (result.Orders, result.Total));
    }

    // ---- Today: the nearest upcoming menu ----

    private static DateOnly TomorrowDate => TashkentTime.Today(DateTimeOffset.UtcNow).AddDays(1);

    [Fact]
    public async Task Today_WithoutTodaysMenu_ShowsTheNearestUpcomingOne()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var later = await MenuEndpointsTests.DraftAsync(api, TomorrowDate.AddDays(2));
        var tomorrow = await MenuEndpointsTests.DraftAsync(api, TomorrowDate);

        var result = await api.GetAsync<TodayResponse>("/api/cook/today");

        Assert.Null(result.Menu);
        var next = Assert.IsType<UpcomingMenu>(result.Next);
        Assert.Equal((tomorrow.Id, TomorrowDate, MenuStatus.Draft), (next.Id, next.Date, next.Status));
        Assert.Equal(tomorrow.DeadlineAt, next.DeadlineAt);
        Assert.Equal((0, 0L), (next.Orders, next.Total));
        Assert.NotEqual(later.Id, next.Id);
    }

    [Fact]
    public async Task Today_UpcomingMenu_CarriesItsStatusAndLiveOrdersSoFar()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var address = await api.PostAsync<AddressResponse>("/api/cook/addresses", new { name = "IT Park", lat = 41.3111, lng = 69.2797, deliveryFee = 5_000 });
        var published = await MenuEndpointsTests.PublishedAsync(api, TomorrowDate);
        var customer = await api.PostAsync<CookCustomerResponse>("/api/cook/customers", new { name = "Mijoz", phone = "90 300 00 03", addressId = address.Id });
        await api.PostAsync<PlacedOrderResponse>($"/api/cook/menus/{published.Id}/orders", new
        {
            clientRequestId = Guid.NewGuid(), cookCustomerId = customer.Id, items = new[] { new { menuItemId = published.Items[0].Id, qty = 2 } }, paymentMethod = "cash",
        });

        var result = await api.GetAsync<TodayResponse>("/api/cook/today");

        var next = Assert.IsType<UpcomingMenu>(result.Next);
        Assert.Equal((published.Id, MenuStatus.Open, 1), (next.Id, next.Status, next.Orders));
        Assert.True(next.Total >= 60_000, $"the 2 portions of 30 000 are counted: {next.Total}");
        Assert.Equal(0, result.Orders); // "today" itself stays empty: these are tomorrow's orders
    }

    [Fact]
    public async Task Today_CancelledUpcomingMenus_AreSkipped()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var cancelled = await MenuEndpointsTests.DraftAsync(api, TomorrowDate);
        var kept = await MenuEndpointsTests.DraftAsync(api, TomorrowDate.AddDays(1));
        await SetStatusAsync(cancelled.Id, MenuStatus.Cancelled);

        Assert.Equal(kept.Id, (await api.GetAsync<TodayResponse>("/api/cook/today")).Next!.Id);

        await SetStatusAsync(kept.Id, MenuStatus.Cancelled);
        var none = await api.GetAsync<TodayResponse>("/api/cook/today");
        Assert.Null(none.Menu);
        Assert.Null(none.Next);
    }

    [Fact]
    public async Task Today_WithATodayMenu_HasNoNext_AndAnotherCooksMenuIsNeverShown()
    {
        using var mine = await CookApi.CreateAsync(fixture);
        using var other = await CookApi.CreateAsync(fixture);
        await MenuEndpointsTests.DraftAsync(other, TomorrowDate);

        var without = await mine.GetAsync<TodayResponse>("/api/cook/today");
        Assert.Null(without.Next); // the other cook's tomorrow menu is not mine (tenant filter)

        Assert.SkipWhen(TashkentTime.TimeOfDay(DateTimeOffset.UtcNow) > new TimeOnly(23, 50), "Too close to midnight in Tashkent.");
        await MenuEndpointsTests.DraftAsync(mine, TomorrowDate);
        var todays = await MenuEndpointsTests.DishAsync(mine, "Osh", 30_000);
        await mine.PostAsync<MenuResponse>("/api/cook/menus", MenuEndpointsTests.MenuBodyAt(TashkentTime.Today(DateTimeOffset.UtcNow), "23:59", null, null, (todays.Id, 30_000, null)));

        var with = await mine.GetAsync<TodayResponse>("/api/cook/today");
        Assert.NotNull(with.Menu);
        Assert.Null(with.Next); // a menu for today wins; "next" only fills the empty day
    }

    private async Task SetStatusAsync(long menuId, MenuStatus status)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        await db.DailyMenus.IgnoreQueryFilters().Where(menu => menu.Id == menuId)
            .ExecuteUpdateAsync(set => set.SetProperty(menu => menu.Status, status), Ct);
    }

    // ---- Start checklist ----

    [Fact]
    public async Task Start_ReflectsWhatTheCookHasSetUp()
    {
        using var api = await CookApi.CreateAsync(fixture);

        var empty = await api.GetAsync<StartChecklistResponse>("/api/cook/start");
        Assert.Equal((true, false, false, 0, 0, 0, false), (empty.BotReady, empty.MainMiniApp, empty.GroupLinkCreated, empty.Groups, empty.Addresses, empty.Dishes, empty.MenuCreated));
        Assert.False(empty.DeliveryFeeSet); // plan decision 5: the personal-address fee (default 0) is a checklist step

        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
            await db.CookBots.IgnoreQueryFilters().Where(bot => bot.CookId == api.Cook.CookId)
                .ExecuteUpdateAsync(set => set.SetProperty(bot => bot.HasMainWebApp, true), Ct);
        }

        await api.GetAsync<GroupLinkResponse>("/api/cook/group-link");
        await new MenuEndpointsTests(fixture).SeedGroupAsync(api);
        await new MenuEndpointsTests(fixture).SeedGroupAsync(api, GroupBotStatus.Kicked);
        await api.PostAsync<AddressResponse>("/api/cook/addresses", new { name = "IT Park", lat = 41.3111, lng = 69.2797, deliveryFee = 5_000 });
        var customer = await api.PostAsync<CookCustomerResponse>("/api/cook/customers", new { name = "Malika", phone = "90 555 77 88" });
        await api.PostAsync<Oshpazim.Api.Addresses.PersonalAddressResponse>(
            $"/api/cook/customers/{customer.Id}/addresses", new { name = "Uy", addressText = "Chilonzor" }); // not a shared address
        await MenuEndpointsTests.DraftAsync(api);
        await api.PutAsync<CookSettingsResponse>("/api/cook/settings", new { workDays = new[] { 1 }, language = "uz", defaultDeliveryFee = 8_000 });

        var done = await api.GetAsync<StartChecklistResponse>("/api/cook/start");
        Assert.Equal((true, true, true, 1, 1, 1, true), (done.BotReady, done.MainMiniApp, done.GroupLinkCreated, done.Groups, done.Addresses, done.Dishes, done.MenuCreated));
        Assert.True(done.DeliveryFeeSet);
    }

    [Fact]
    public async Task Start_DeliveryFeeStep_IsDoneByAnExplicitSave_EvenOfZero_NotByTheDefault()
    {
        using var api = await CookApi.CreateAsync(fixture);
        Assert.False((await api.GetAsync<StartChecklistResponse>("/api/cook/start")).DeliveryFeeSet);
        Assert.False((await api.GetAsync<CookSettingsResponse>("/api/cook/settings")).DefaultDeliveryFeeSet); // the form shows an empty field

        // Saving the settings without the fee field leaves the step open: the default 0 is not an answer.
        await api.PutAsync<CookSettingsResponse>("/api/cook/settings", new { workDays = new[] { 1 }, language = "uz" });
        Assert.False((await api.GetAsync<StartChecklistResponse>("/api/cook/start")).DeliveryFeeSet);

        // 0 saved on purpose (free delivery to personal addresses) completes it.
        var saved = await api.PutAsync<CookSettingsResponse>("/api/cook/settings", new { workDays = new[] { 1 }, language = "uz", defaultDeliveryFee = 0 });
        Assert.Equal((0L, true), (saved.DefaultDeliveryFee, saved.DefaultDeliveryFeeSet));
        Assert.True((await api.GetAsync<StartChecklistResponse>("/api/cook/start")).DeliveryFeeSet);

        // A later save without the field keeps it done.
        await api.PutAsync<CookSettingsResponse>("/api/cook/settings", new { workDays = new[] { 1, 2 }, language = "uz" });
        Assert.True((await api.GetAsync<StartChecklistResponse>("/api/cook/start")).DeliveryFeeSet);
    }
}
