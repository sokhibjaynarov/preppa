using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Cooks;
using Preppa.Api.Telegram.MenuPosts;
using Preppa.Api.Tests.Bonuses;
using Preppa.Api.Tests.Customers;
using Preppa.Api.Tests.Deadlines;
using Preppa.Domain;
using Preppa.Domain.Cooks;
using Preppa.Domain.Menus;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;
using static Preppa.Api.Tests.Cooks.MenuSetsTests;

namespace Preppa.Api.Tests.Cooks;

/// <summary>
/// SPEC "Oshpaz paneli" 4: when a menu is published, scheduled or opened at its time, a row whose own dish or set is
/// archived leaves it, with its composition copy, bonuses and hidden rows. An active set keeps an archived dish, and a
/// menu with too little left to sell is not published and keeps its rows. One rule in all three places.
/// </summary>
public sealed class ArchivedMenuRowsTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => CookApi.Ct;

    private static DateOnly Tomorrow => TashkentTime.Today(DateTimeOffset.UtcNow).AddDays(1);

    private static DateTimeOffset PublishAt => TashkentTime.At(Tomorrow, new TimeOnly(8, 0));

    private static object WithBonus(object item, long bonusId)
    {
        var node = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(item, CookApi.Json))!;
        node["bonusIds"] = new JsonArray(bonusId);
        return node;
    }

    private static Task<MenuResponse> DraftAsync(CookApi api, string? sellMode, params object[] items) =>
        api.PostAsync<MenuResponse>("/api/cook/menus", Body(Tomorrow, sellMode, items));

    private static Task<MenuResponse> PublishAsync(CookApi api, long menuId) =>
        api.PostAsync<MenuResponse>($"/api/cook/menus/{menuId}/publish", new { groupIds = Array.Empty<long>() });

    private static Task<MenuResponse> ScheduleAsync(CookApi api, long menuId, params long[] groupIds) =>
        api.PostAsync<MenuResponse>($"/api/cook/menus/{menuId}/publish", new { groupIds, publishAt = PublishAt });

    private static Task<MenuResponse> GetAsync(CookApi api, long menuId) => api.GetAsync<MenuResponse>($"/api/cook/menus/{menuId}");

    private static Task ArchiveDishAsync(CookApi api, long dishId) => api.PostAsync<DishResponse>($"/api/cook/dishes/{dishId}/archive", new { });

    private static Task ArchiveSetAsync(CookApi api, long setId) => api.PostAsync<SetResponse>($"/api/cook/sets/{setId}/archive", new { });

    private static async Task<ProblemCode> SendAsync(Task<HttpResponseMessage> request)
    {
        using var response = await request;
        return new(response.StatusCode, await DishEndpointsTests.CodeAsync(response));
    }

    /// <summary>What the database holds for the menu: its rows, their composition copies and their bonus links.</summary>
    private Task<(int Rows, int Components, int Bonuses)> StoredAsync(long menuId) =>
        DeadlineWorld.WithDbAsync(fixture.Services, async db =>
        {
            var rowIds = await db.DailyMenuItems.IgnoreQueryFilters().Where(item => item.MenuId == menuId).Select(item => item.Id).ToListAsync(Ct);
            return (
                rowIds.Count,
                await db.DailyMenuSetItems.IgnoreQueryFilters().CountAsync(component => rowIds.Contains(component.MenuItemId), Ct),
                await db.MenuItemBonuses.IgnoreQueryFilters().CountAsync(link => rowIds.Contains(link.MenuItemId), Ct));
        });

    /// <summary>The scheduled menu's time has come: the publisher's own step, as its worker runs it (no tenant).</summary>
    private async Task OpenAsync(CookApi api, long menuId)
    {
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<PreppaDbContext>().Database.ExecuteSqlAsync(
                $"UPDATE daily_menus SET publish_at = now() - interval '1 minute' WHERE id = {menuId} AND cook_id = {api.Cook.CookId}", Ct);
        }

        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<MenuPostSender>().OpenScheduledAsync(menuId, Ct);
        }
    }

    // ---- publish ----

    [Fact]
    public async Task Publish_ArchivedDish_LeavesTheCooksAndTheCustomersMenu()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var c = await CatalogAsync(api);
        var tea = await BonusTestKit.CreateAsync(api, "Choy");
        var draft = await DraftAsync(api, null, D(c.Palov, 35_000), WithBonus(D(c.Salad, 8_000), tea.Id));
        await ArchiveDishAsync(api, c.Salad);

        var published = await PublishAsync(api, draft.Id);

        Assert.Equal(MenuStatus.Open, published.Status);
        Assert.Equal([(long?)c.Palov], published.Items.Select(item => item.DishId));
        Assert.Equal((1, 0, 0), await StoredAsync(draft.Id));
        using var customer = fixture.CreateClient(await CustomerTokenAsync(api));
        var seen = await BonusTestKit.JsonAsync(customer, $"/api/customer/menus/{draft.Id}");
        Assert.Equal(["Palov"], seen["items"]!.AsArray().Select(item => item!["name"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Publish_ArchivedSet_TakesItsCompositionBonusesAndHiddenRows_WhatAnotherSetHoldsStays()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var c = await CatalogAsync(api);
        var tea = await BonusTestKit.CreateAsync(api, "Choy");
        // Set A = Palov + 2 Non, set B = Palov + Achichuk: only Non hangs on set A alone.
        var draft = await DraftAsync(api, "sets", WithBonus(S(c.SetA, 40_000), tea.Id), S(c.SetB, 42_000), D(c.Palov, 0, 20, listed: false));
        await ArchiveSetAsync(api, c.SetA);

        var published = await PublishAsync(api, draft.Id);

        Assert.Equal([(long?)c.SetB], published.Items.Where(item => item.SetId is not null).Select(item => item.SetId));
        Assert.Equal(
            new[] { (c.Palov, (int?)20), (c.Salad, null) }.Order(),
            published.Items.Where(item => item.DishId is not null).Select(item => (item.DishId!.Value, item.PortionLimit)).Order());
        Assert.Equal((3, 2, 0), await StoredAsync(draft.Id));
    }

    [Fact]
    public async Task Publish_ArchivedDishThatASetHolds_IsNoLongerSoldAlone_TheSetKeepsIt()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var c = await CatalogAsync(api);
        var tea = await BonusTestKit.CreateAsync(api, "Choy");
        var snack = await api.PostAsync<SetResponse>("/api/cook/sets", SetEndpointsTests.SetBody("Yengil set", 11_000, (c.Salad, 1), (c.Bread, 1)));
        var draft = await DraftAsync(
            api, "mixed", S(c.SetA, 40_000), S(snack.Id, 11_000), WithBonus(D(c.Palov, 36_000, 20), tea.Id), D(c.Salad, 9_000));
        await ArchiveDishAsync(api, c.Palov);

        var published = await PublishAsync(api, draft.Id);

        // The set was written with Palov and stays as it was; Palov's own row counts the set's portions only.
        Assert.Contains(published.Items, item => item.SetId == c.SetA && item.Components.Any(component => component.DishId == c.Palov));
        var palov = Assert.Single(published.Items, item => item.DishId == c.Palov);
        Assert.Equal((false, 35_000L, (int?)20), (palov.Listed, palov.Price, palov.PortionLimit));
        Assert.Empty(palov.Bonuses!);
        Assert.Contains(published.Items, item => item.DishId == c.Salad && item.Listed);
    }

    [Fact]
    public async Task Publish_Refused_LeavesTheDraftAsItWas()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var c = await CatalogAsync(api);
        var tea = await BonusTestKit.CreateAsync(api, "Choy");
        var mixed = await DraftAsync(api, "mixed", S(c.SetA, 40_000), WithBonus(D(c.Salad, 8_000), tea.Id));
        var separate = await api.PostAsync<MenuResponse>(
            "/api/cook/menus", Body(Tomorrow.AddDays(1), null, D(c.Palov, 35_000), WithBonus(D(c.Salad, 8_000), tea.Id)));
        await ArchiveDishAsync(api, c.Salad);

        // No dish is left to sell on its own; and a refusal after the rows were checked.
        var tooLittle = await SendAsync(api.Client.PostAsJsonAsync(
            $"/api/cook/menus/{mixed.Id}/publish", new { groupIds = Array.Empty<long>() }, CookApi.Json, Ct));
        var badGroup = await SendAsync(api.Client.PostAsJsonAsync(
            $"/api/cook/menus/{separate.Id}/publish", new { groupIds = new[] { long.MaxValue } }, CookApi.Json, Ct));

        Assert.Equal(new ProblemCode(HttpStatusCode.BadRequest, "mixed_needs_both"), tooLittle);
        Assert.Equal(new ProblemCode(HttpStatusCode.BadRequest, "invalid_groups"), badGroup);
        Assert.Equal((4, 2, 1), await StoredAsync(mixed.Id)); // set A, Achichuk, the hidden Palov and Non
        Assert.Equal((2, 0, 1), await StoredAsync(separate.Id));
        Assert.True(Assert.Single((await GetAsync(api, mixed.Id)).Items, item => item.DishId == c.Salad).Archived);
        Assert.True(Assert.Single((await GetAsync(api, separate.Id)).Items, item => item.DishId == c.Salad).Archived);
    }

    // ---- scheduling and the scheduled opening ----

    [Fact]
    public async Task Schedule_ArchivedRowsLeaveAtOnce()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var c = await CatalogAsync(api);
        var draft = await DraftAsync(api, "mixed", S(c.SetA, 40_000), S(c.SetB, 42_000), D(c.Salad, 8_000), D(c.Bread, 4_000));
        await ArchiveSetAsync(api, c.SetB);
        await ArchiveDishAsync(api, c.Salad);

        var scheduled = await ScheduleAsync(api, draft.Id);

        Assert.Equal(MenuStatus.Scheduled, scheduled.Status);
        Assert.Equal(
            [(c.SetA, null, true), (null, c.Palov, false), (null, c.Bread, true)],
            scheduled.Items.Select(item => (item.SetId, item.DishId, item.Listed)).OrderBy(row => row.DishId ?? 0));
    }

    [Fact]
    public async Task ScheduledMenu_ArchivedWhileWaiting_LeaveWhenItOpens()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var c = await CatalogAsync(api);
        var tea = await BonusTestKit.CreateAsync(api, "Choy");
        var draft = await DraftAsync(
            api, "mixed", S(c.SetA, 40_000), WithBonus(S(c.SetB, 42_000), tea.Id), WithBonus(D(c.Salad, 8_000), tea.Id), D(c.Bread, 4_000));
        await ScheduleAsync(api, draft.Id);
        await ArchiveSetAsync(api, c.SetB);
        await ArchiveDishAsync(api, c.Salad);

        await OpenAsync(api, draft.Id);

        var opened = await GetAsync(api, draft.Id);
        Assert.Equal(MenuStatus.Open, opened.Status);
        Assert.Equal(
            [(c.SetA, null, true), (null, c.Palov, false), (null, c.Bread, true)],
            opened.Items.Select(item => (item.SetId, item.DishId, item.Listed)).OrderBy(row => row.DishId ?? 0));
        Assert.Equal((3, 2, 0), await StoredAsync(draft.Id));
    }

    [Fact]
    public async Task ScheduledMenu_NothingLeftToSell_GoesBackToDraft_NoPost_TheCookIsTold()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var c = await CatalogAsync(api);
        var groupId = await new MenuEndpointsTests(fixture).SeedGroupAsync(api);
        var draft = await DraftAsync(api, null, D(c.Palov, 35_000));
        await ScheduleAsync(api, draft.Id, groupId);
        await ArchiveDishAsync(api, c.Palov);

        await OpenAsync(api, draft.Id);

        var menu = await GetAsync(api, draft.Id);
        Assert.Equal((MenuStatus.Draft, (DateTimeOffset?)null), (menu.Status, menu.PublishAt));
        Assert.Empty(menu.Posts);
        Assert.True(Assert.Single(menu.Items).Archived); // the cook sees what is wrong and can restore the dish
        var told = Assert.Single(await DeadlineWorld.CookMessagesAsync(fixture, api.Cook));
        Assert.Contains($"{Tomorrow:dd.MM.yyyy} menyusi e'lon qilinmadi", told);
        Assert.Contains("qoralamaga qaytdi", told);

        // Restored, it is published as usual.
        await api.PostAsync<DishResponse>($"/api/cook/dishes/{c.Palov}/restore", new { });
        Assert.Equal(MenuStatus.Open, (await PublishAsync(api, draft.Id)).Status);
    }

    [Fact]
    public async Task ScheduledMenu_EditedToLessThanItsModeNeeds_IsRefused_ADraftIsSaved()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var c = await CatalogAsync(api);
        var menu = await DraftAsync(api, "mixed", S(c.SetA, 40_000), D(c.Salad, 8_000));
        var setsOnly = Body(Tomorrow, "mixed", S(c.SetA, 41_000));
        Assert.Equal(41_000, (await api.PutAsync<MenuResponse>($"/api/cook/menus/{menu.Id}", setsOnly)).Items.Single(item => item.SetId == c.SetA).Price);
        await api.PutAsync<MenuResponse>($"/api/cook/menus/{menu.Id}", Body(Tomorrow, "mixed", S(c.SetA, 40_000), D(c.Salad, 8_000)));
        await ScheduleAsync(api, menu.Id);

        var refused = await SendAsync(api.Client.PutAsJsonAsync($"/api/cook/menus/{menu.Id}", setsOnly, CookApi.Json, Ct));

        Assert.Equal(new ProblemCode(HttpStatusCode.BadRequest, "mixed_needs_both"), refused);
        var kept = await GetAsync(api, menu.Id);
        Assert.Equal(MenuStatus.Scheduled, kept.Status);
        Assert.Equal(40_000, kept.Items.Single(item => item.SetId == c.SetA).Price);
        Assert.Contains(kept.Items, item => item.DishId == c.Salad && item.Listed);
    }

    /// <summary>A Telegram customer of the cook with a profile, and their Mini App token.</summary>
    private async Task<string> CustomerTokenAsync(CookApi api)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        var telegramId = Seed.ApiSeed.NextTelegramId();
        var user = new User { TelegramUserId = telegramId, FirstName = "Mijoz" };
        db.Users.Add(user);
        await db.SaveChangesAsync(Ct);
        db.CookCustomers.Add(new CookCustomer { CookId = api.Cook.CookId, UserId = user.Id });
        await db.SaveChangesAsync(Ct);
        return CustomerApi.Token(fixture.Services, api.Cook, user.Id, telegramId);
    }
}
