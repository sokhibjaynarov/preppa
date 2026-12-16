using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Cooks;
using Preppa.Domain;
using Preppa.Domain.Menus;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Api.Tests.Cooks;

/// <summary>
/// Step 17 menu API (SPEC "Setlar" → "Sotuv usuli", "Menyudagi set", "Yashirin porsiya qatorlari"): sell modes, set rows
/// with their composition copy, hidden component rows (<c>listed = false</c>), promotion without duplicates.
/// </summary>
public sealed class MenuSetsTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => CookApi.Ct;

    private static DateOnly Tomorrow => TashkentTime.Today(DateTimeOffset.UtcNow).AddDays(1);

    internal static object D(long dishId, long price, int? limit = null, bool? listed = null) =>
        new { dishId, price, portionLimit = limit, listed };

    internal static object S(long setId, long price, int? limit = null) => new { setId, price, portionLimit = limit };

    internal static object Body(DateOnly date, string? sellMode, params object[] items) =>
        new { date, deadline = "11:00", deliveryFrom = "12:30", deliveryTo = "13:30", sellMode, items };

    /// <summary>Palov 35 000, Achichuk 8 000, Non 4 000; set A = Palov + 2 Non (40 000), set B = Palov + Achichuk (42 000).</summary>
    internal sealed record Catalog(long Palov, long Salad, long Bread, long SetA, long SetB);

    internal static async Task<Catalog> CatalogAsync(CookApi api)
    {
        var palov = await SetEndpointsTests.DishAsync(api, "Palov", 35_000);
        var salad = await SetEndpointsTests.DishAsync(api, "Achichuk", 8_000, "salad");
        var bread = await SetEndpointsTests.DishAsync(api, "Non", 4_000, "other");
        var a = await api.PostAsync<SetResponse>("/api/cook/sets", SetEndpointsTests.SetBody("Tushlik set", 40_000, (palov.Id, 1), (bread.Id, 2)));
        var b = await api.PostAsync<SetResponse>("/api/cook/sets", SetEndpointsTests.SetBody("Salatli set", 42_000, (palov.Id, 1), (salad.Id, 1)));
        return new Catalog(palov.Id, salad.Id, bread.Id, a.Id, b.Id);
    }

    private static MenuItemResponse DishRow(MenuResponse menu, long dishId) => Assert.Single(menu.Items, item => item.DishId == dishId);

    private static MenuItemResponse SetRow(MenuResponse menu, long setId) => Assert.Single(menu.Items, item => item.SetId == setId);

    private async Task<ProblemCode> SendAsync(HttpResponseMessage response) =>
        new(response.StatusCode, await DishEndpointsTests.CodeAsync(response));

    internal sealed record ProblemCode(HttpStatusCode Status, string? Code);

    private async Task<List<(long DishId, int Qty)>> CompositionAsync(long menuItemId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        return (await db.DailyMenuSetItems.IgnoreQueryFilters().Where(row => row.MenuItemId == menuItemId).OrderBy(row => row.DishId)
            .Select(row => new { row.DishId, row.Qty }).ToListAsync(Ct)).Select(row => (row.DishId, row.Qty)).ToList();
    }

    private async Task SetSoldAsync(long menuItemId, int sold)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        await db.DailyMenuItems.IgnoreQueryFilters().Where(item => item.Id == menuItemId)
            .ExecuteUpdateAsync(set => set.SetProperty(item => item.SoldCount, sold), Ct);
    }

    private static Task<MenuResponse> PublishAsync(CookApi api, long menuId) =>
        api.PostAsync<MenuResponse>($"/api/cook/menus/{menuId}/publish", new { groupIds = Array.Empty<long>() });

    // ---- Create and the rows it writes ----

    [Fact]
    public async Task Create_WithoutSellMode_IsSeparate()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var c = await CatalogAsync(api);

        var menu = await api.PostAsync<MenuResponse>("/api/cook/menus", Body(Tomorrow, null, D(c.Palov, 35_000)));

        Assert.Equal(MenuSellMode.Separate, menu.SellMode);
        Assert.True(DishRow(menu, c.Palov).Listed);
        Assert.Equal(MenuItemKind.Dish, DishRow(menu, c.Palov).Kind);
    }

    [Fact]
    public async Task Create_Sets_WritesSetRows_TheirComposition_AndHiddenRowsForEveryComponent()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var c = await CatalogAsync(api);

        var menu = await api.PostAsync<MenuResponse>("/api/cook/menus", Body(
            Tomorrow, "sets", S(c.SetA, 39_000, 10), S(c.SetB, 42_000), D(c.Palov, 0, 20, listed: false)));

        Assert.Equal(MenuSellMode.Sets, menu.SellMode);
        var a = SetRow(menu, c.SetA);
        Assert.Equal((MenuItemKind.Set, "Tushlik set", 39_000L, (int?)10, (long?)null), (a.Kind, a.Name, a.Price, a.PortionLimit, a.DishId));
        Assert.Equal([("Palov", 1), ("Non", 2)], a.Components.Select(component => (component.Name, component.Qty)));
        Assert.Equal([(c.Palov, 1), (c.Bread, 2)], (await CompositionAsync(a.Id)).OrderBy(row => row.DishId == c.Bread));
        var palov = DishRow(menu, c.Palov);
        Assert.Equal((false, 35_000L, (int?)20), (palov.Listed, palov.Price, palov.PortionLimit)); // catalog price, the cook's limit
        Assert.Equal((false, 4_000L, (int?)null), (DishRow(menu, c.Bread).Listed, DishRow(menu, c.Bread).Price, DishRow(menu, c.Bread).PortionLimit));
        Assert.False(DishRow(menu, c.Salad).Listed);
        Assert.Equal(5, menu.Items.Count); // two sets, three dishes, no duplicate palov
    }

    [Fact]
    public async Task Create_Mixed_ListedComponentKeepsOneRow_OthersHidden_StrayHiddenRequestDropped()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var c = await CatalogAsync(api);
        var lagmon = await SetEndpointsTests.DishAsync(api, "Lag'mon", 30_000);

        var menu = await api.PostAsync<MenuResponse>("/api/cook/menus", Body(
            Tomorrow, "mixed", S(c.SetA, 40_000), D(c.Palov, 36_000, 20), D(lagmon.Id, 30_000), D(c.Salad, 0, 5, listed: false)));

        var palov = DishRow(menu, c.Palov);
        Assert.Equal((true, 36_000L, (int?)20), (palov.Listed, palov.Price, palov.PortionLimit));
        Assert.False(DishRow(menu, c.Bread).Listed);
        Assert.True(DishRow(menu, lagmon.Id).Listed);
        Assert.DoesNotContain(menu.Items, item => item.DishId == c.Salad); // hidden but in no chosen set: dropped
    }

    [Fact]
    public async Task ModeAndKind_AreChecked()
    {
        using var api = await CookApi.CreateAsync(fixture);
        using var other = await CookApi.CreateAsync(fixture);
        var c = await CatalogAsync(api);
        var foreign = await CatalogAsync(other);
        var archivedSet = await api.PostAsync<SetResponse>("/api/cook/sets", SetEndpointsTests.SetBody("Eski", 10_000, (c.Palov, 2)));
        await api.PostAsync<SetResponse>($"/api/cook/sets/{archivedSet.Id}/archive", new { });
        var tea = await SetEndpointsTests.DishAsync(api, "Choy", 3_000, "drink");
        var withTea = await api.PostAsync<SetResponse>("/api/cook/sets", SetEndpointsTests.SetBody("Choyli", 10_000, (c.Palov, 1), (tea.Id, 1)));
        await api.PostAsync<DishResponse>($"/api/cook/dishes/{tea.Id}/archive", new { });

        (object Body, string? Code)[] cases =
        [
            (Body(Tomorrow, "separate", S(c.SetA, 40_000)), "sets_not_allowed"),
            (Body(Tomorrow, null, S(c.SetA, 40_000)), "sets_not_allowed"),
            (Body(Tomorrow, "sets", S(c.SetA, 40_000), D(c.Salad, 8_000)), "dishes_not_allowed"),
            (Body(Tomorrow, "mixed", new { dishId = c.Palov, setId = c.SetA, price = 1 }), "item_kind"),
            (Body(Tomorrow, "mixed", new { price = 1 }), "item_kind"),
            (Body(Tomorrow, "sets", S(withTea.Id, 10_000)), "set_has_archived_dish"),
            (Body(Tomorrow, "sets", S(archivedSet.Id, 10_000)), null),
            (Body(Tomorrow, "sets", S(foreign.SetA, 10_000)), null),
            (Body(Tomorrow, "sets", S(c.SetA, 10_000), S(c.SetA, 10_000)), null),
            (Body(Tomorrow, "sets", S(c.SetA, 0)), null),
        ];

        foreach (var (body, code) in cases)
        {
            using var response = await api.Client.PostAsJsonAsync("/api/cook/menus", body, CookApi.Json, Ct);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            if (code is not null)
            {
                Assert.Equal(code, await DishEndpointsTests.CodeAsync(response));
            }
        }
    }

    [Fact]
    public async Task CatalogChange_LeavesTheMenuCopy_ResaveRefreshesIt()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var c = await CatalogAsync(api);
        var menu = await api.PostAsync<MenuResponse>("/api/cook/menus", Body(Tomorrow, "sets", S(c.SetA, 40_000)));

        await api.PutAsync<SetResponse>($"/api/cook/sets/{c.SetA}", SetEndpointsTests.SetBody("Tushlik set", 40_000, (c.Palov, 1), (c.Salad, 1)));

        var before = await api.GetAsync<MenuResponse>($"/api/cook/menus/{menu.Id}");
        Assert.Equal([c.Palov, c.Bread], SetRow(before, c.SetA).Components.Select(component => component.DishId));
        var resaved = await api.PutAsync<MenuResponse>($"/api/cook/menus/{menu.Id}", Body(Tomorrow, "sets", S(c.SetA, 40_000)));
        Assert.Equal([c.Palov, c.Salad], SetRow(resaved, c.SetA).Components.Select(component => component.DishId));
        Assert.DoesNotContain(resaved.Items, item => item.DishId == c.Bread);
    }

    [Fact]
    public async Task Draft_SetsToMixed_KeepsRowsHidden()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var c = await CatalogAsync(api);
        var menu = await api.PostAsync<MenuResponse>("/api/cook/menus", Body(Tomorrow, "sets", S(c.SetA, 40_000), D(c.Palov, 0, 20, listed: false)));

        var mixed = await api.PutAsync<MenuResponse>($"/api/cook/menus/{menu.Id}", Body(Tomorrow, "mixed", S(c.SetA, 40_000), D(c.Palov, 0, 20, listed: false)));

        Assert.Equal(MenuSellMode.Mixed, mixed.SellMode);
        Assert.Equal((false, (int?)20), (DishRow(mixed, c.Palov).Listed, DishRow(mixed, c.Palov).PortionLimit));
    }

    // ---- Publish ----

    [Fact]
    public async Task Publish_NeedsWhatTheModeSells()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var c = await CatalogAsync(api);
        var lagmon = await SetEndpointsTests.DishAsync(api, "Lag'mon", 30_000);
        (string Mode, object[] Items, string Code)[] cases =
        [
            ("sets", [], "no_items"),
            ("mixed", [], "no_items"),
            ("mixed", [S(c.SetA, 40_000)], "mixed_needs_both"),
            ("mixed", [S(c.SetA, 40_000), D(c.Palov, 0, 20, listed: false)], "mixed_needs_both"),
            ("mixed", [D(lagmon.Id, 30_000)], "mixed_needs_both"),
        ];

        for (var i = 0; i < cases.Length; i++)
        {
            // An empty draft can no longer be saved (400 no_items): one from before that rule is written directly.
            var draft = cases[i].Items.Length == 0
                ? await EmptyDraftAsync(api, Tomorrow.AddDays(10 + i), Enum.Parse<MenuSellMode>(cases[i].Mode, ignoreCase: true))
                : await api.PostAsync<MenuResponse>("/api/cook/menus", Body(Tomorrow.AddDays(10 + i), cases[i].Mode, cases[i].Items));
            using var response = await api.Client.PostAsJsonAsync($"/api/cook/menus/{draft.Id}/publish", new { groupIds = Array.Empty<long>() }, CookApi.Json, Ct);
            Assert.Equal((HttpStatusCode.BadRequest, cases[i].Code), (response.StatusCode, await DishEndpointsTests.CodeAsync(response)));
        }

        var ok = await api.PostAsync<MenuResponse>("/api/cook/menus", Body(Tomorrow.AddDays(1), "mixed", S(c.SetA, 40_000), D(lagmon.Id, 30_000)));
        Assert.Equal(MenuStatus.Open, (await PublishAsync(api, ok.Id)).Status);
        var sets = await api.PostAsync<MenuResponse>("/api/cook/menus", Body(Tomorrow.AddDays(2), "sets", S(c.SetA, 40_000)));
        Assert.Equal(MenuStatus.Open, (await PublishAsync(api, sets.Id)).Status);
    }

    [Fact]
    public async Task Published_ModeIsLocked()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var c = await CatalogAsync(api);
        var menu = await api.PostAsync<MenuResponse>("/api/cook/menus", Body(Tomorrow, "sets", S(c.SetA, 40_000)));
        await PublishAsync(api, menu.Id);

        using var changed = await api.Client.PutAsJsonAsync($"/api/cook/menus/{menu.Id}", Body(Tomorrow, "mixed", S(c.SetA, 40_000), D(c.Salad, 8_000)), CookApi.Json, Ct);
        using var same = await api.Client.PutAsJsonAsync($"/api/cook/menus/{menu.Id}", Body(Tomorrow, "sets", S(c.SetA, 40_000)), CookApi.Json, Ct);

        Assert.Equal(new ProblemCode(HttpStatusCode.Conflict, "mode_locked"), await SendAsync(changed));
        Assert.Equal(new ProblemCode(HttpStatusCode.Conflict, "menu_published"), await SendAsync(same));
    }

    // ---- After publishing: add, promote, patch, delete ----

    [Fact]
    public async Task PublishedMixed_AddSet_WritesHiddenRowsOnlyForNewComponents()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var c = await CatalogAsync(api);
        var menu = await api.PostAsync<MenuResponse>("/api/cook/menus", Body(Tomorrow, "mixed", S(c.SetA, 40_000), D(c.Palov, 35_000, 20)));
        await PublishAsync(api, menu.Id);
        var palovRow = DishRow(menu, c.Palov);
        await SetSoldAsync(palovRow.Id, 7);

        var added = await api.PostAsync<MenuItemResponse>($"/api/cook/menus/{menu.Id}/items", S(c.SetB, 42_000, 5));

        Assert.Equal((MenuItemKind.Set, c.SetB, 42_000L, (int?)5), (added.Kind, added.SetId, added.Price, added.PortionLimit));
        var after = await api.GetAsync<MenuResponse>($"/api/cook/menus/{menu.Id}");
        Assert.Equal((palovRow.Id, 7, true), (DishRow(after, c.Palov).Id, DishRow(after, c.Palov).SoldCount, DishRow(after, c.Palov).Listed));
        var salad = DishRow(after, c.Salad);
        Assert.Equal((false, 0, 8_000L), (salad.Listed, salad.SoldCount, salad.Price));
        Assert.Equal([(c.Palov, 1), (c.Salad, 1)], (await CompositionAsync(added.Id)).OrderBy(row => row.DishId == c.Salad));

        using var again = await api.Client.PostAsJsonAsync($"/api/cook/menus/{menu.Id}/items", S(c.SetB, 42_000), CookApi.Json, Ct);
        Assert.Equal(new ProblemCode(HttpStatusCode.Conflict, "set_on_menu"), await SendAsync(again));
    }

    [Fact]
    public async Task PublishedMixed_AddingAHiddenDish_PromotesTheSameRow()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var c = await CatalogAsync(api);
        var lagmon = await SetEndpointsTests.DishAsync(api, "Lag'mon", 30_000);
        var menu = await api.PostAsync<MenuResponse>("/api/cook/menus", Body(Tomorrow, "mixed", S(c.SetA, 40_000), D(lagmon.Id, 30_000), D(c.Palov, 0, 20, listed: false)));
        await PublishAsync(api, menu.Id);
        var hidden = DishRow(menu, c.Palov);
        await SetSoldAsync(hidden.Id, 12);

        var promoted = await api.PostAsync<MenuItemResponse>($"/api/cook/menus/{menu.Id}/items", D(c.Palov, 99_000));

        Assert.Equal((hidden.Id, true, 12, (int?)20, 35_000L), (promoted.Id, promoted.Listed, promoted.SoldCount, promoted.PortionLimit, promoted.Price));
        var after = await api.GetAsync<MenuResponse>($"/api/cook/menus/{menu.Id}");
        Assert.Single(after.Items, item => item.DishId == c.Palov);
        using var again = await api.Client.PostAsJsonAsync($"/api/cook/menus/{menu.Id}/items", D(c.Palov, 35_000), CookApi.Json, Ct);
        Assert.Equal(new ProblemCode(HttpStatusCode.Conflict, "dish_on_menu"), await SendAsync(again));
    }

    [Fact]
    public async Task PublishedMixed_PromoteWithALimitBelowSold_Returns409()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var c = await CatalogAsync(api);
        var lagmon = await SetEndpointsTests.DishAsync(api, "Lag'mon", 30_000);
        var menu = await api.PostAsync<MenuResponse>("/api/cook/menus", Body(Tomorrow, "mixed", S(c.SetA, 40_000), D(lagmon.Id, 30_000)));
        await PublishAsync(api, menu.Id);
        await SetSoldAsync(DishRow(menu, c.Palov).Id, 12);

        using var response = await api.Client.PostAsJsonAsync($"/api/cook/menus/{menu.Id}/items", D(c.Palov, 35_000, 10), CookApi.Json, Ct);

        Assert.Equal(new ProblemCode(HttpStatusCode.Conflict, "limit_below_sold"), await SendAsync(response));
        Assert.False(DishRow(await api.GetAsync<MenuResponse>($"/api/cook/menus/{menu.Id}"), c.Palov).Listed);
    }

    [Fact]
    public async Task DraftMixed_AddingAHiddenDish_PromotesWithTheNewPrice()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var c = await CatalogAsync(api);
        var menu = await api.PostAsync<MenuResponse>("/api/cook/menus", Body(Tomorrow, "mixed", S(c.SetA, 40_000)));

        var promoted = await api.PostAsync<MenuItemResponse>($"/api/cook/menus/{menu.Id}/items", D(c.Bread, 5_000, 30));

        Assert.Equal((DishRow(menu, c.Bread).Id, true, 5_000L, (int?)30), (promoted.Id, promoted.Listed, promoted.Price, promoted.PortionLimit));
    }

    [Fact]
    public async Task PublishedSets_AddsOnlySets_PublishedSeparate_OnlyDishes()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var c = await CatalogAsync(api);
        var lagmon = await SetEndpointsTests.DishAsync(api, "Lag'mon", 30_000);
        var sets = await api.PostAsync<MenuResponse>("/api/cook/menus", Body(Tomorrow, "sets", S(c.SetA, 40_000)));
        await PublishAsync(api, sets.Id);
        var separate = await api.PostAsync<MenuResponse>("/api/cook/menus", Body(Tomorrow.AddDays(1), "separate", D(lagmon.Id, 30_000)));
        await PublishAsync(api, separate.Id);

        using var dishToSets = await api.Client.PostAsJsonAsync($"/api/cook/menus/{sets.Id}/items", D(c.Palov, 35_000), CookApi.Json, Ct);
        using var setToSeparate = await api.Client.PostAsJsonAsync($"/api/cook/menus/{separate.Id}/items", S(c.SetA, 40_000), CookApi.Json, Ct);

        Assert.Equal(new ProblemCode(HttpStatusCode.BadRequest, "dishes_not_allowed"), await SendAsync(dishToSets));
        Assert.Equal(new ProblemCode(HttpStatusCode.BadRequest, "sets_not_allowed"), await SendAsync(setToSeparate));
        Assert.Equal(MenuItemKind.Set, (await api.PostAsync<MenuItemResponse>($"/api/cook/menus/{sets.Id}/items", S(c.SetB, 42_000))).Kind);
    }

    [Fact]
    public async Task Patch_HiddenRow_LimitAndSoldOutOnly_SetPriceLockedAfterPublish()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var c = await CatalogAsync(api);
        var menu = await api.PostAsync<MenuResponse>("/api/cook/menus", Body(Tomorrow, "sets", S(c.SetA, 40_000, 10), D(c.Palov, 0, 20, listed: false)));
        var hidden = DishRow(menu, c.Palov);
        var set = SetRow(menu, c.SetA);

        using var draftHiddenPrice = await api.Client.PatchAsJsonAsync($"/api/cook/menus/{menu.Id}/items/{hidden.Id}", new { price = 1_000 }, CookApi.Json, Ct);
        Assert.Equal(new ProblemCode(HttpStatusCode.Conflict, "price_locked"), await SendAsync(draftHiddenPrice));
        Assert.Equal(38_000, (await api.PatchAsync<MenuItemResponse>($"/api/cook/menus/{menu.Id}/items/{set.Id}", new { price = 38_000 })).Price);

        await PublishAsync(api, menu.Id);
        await SetSoldAsync(hidden.Id, 6);
        await SetSoldAsync(set.Id, 4);
        Assert.Equal((int?)8, (await api.PatchAsync<MenuItemResponse>($"/api/cook/menus/{menu.Id}/items/{hidden.Id}", new { portionLimit = 8 })).PortionLimit);
        Assert.True((await api.PatchAsync<MenuItemResponse>($"/api/cook/menus/{menu.Id}/items/{hidden.Id}", new { soldOut = true })).SoldOut);
        using var belowSold = await api.Client.PatchAsJsonAsync($"/api/cook/menus/{menu.Id}/items/{set.Id}", new { portionLimit = 3 }, CookApi.Json, Ct);
        Assert.Equal(new ProblemCode(HttpStatusCode.Conflict, "limit_below_sold"), await SendAsync(belowSold));
        using var setPrice = await api.Client.PatchAsJsonAsync($"/api/cook/menus/{menu.Id}/items/{set.Id}", new { price = 30_000 }, CookApi.Json, Ct);
        Assert.Equal(new ProblemCode(HttpStatusCode.Conflict, "price_locked"), await SendAsync(setPrice));
    }

    [Fact]
    public async Task DraftDelete_ListedComponentTurnsHidden_SetTakesItsOrphanRows()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var c = await CatalogAsync(api);
        var lagmon = await SetEndpointsTests.DishAsync(api, "Lag'mon", 30_000);
        var menu = await api.PostAsync<MenuResponse>("/api/cook/menus", Body(
            Tomorrow, "mixed", S(c.SetA, 40_000), S(c.SetB, 42_000), D(c.Palov, 36_000, 20), D(lagmon.Id, 30_000)));

        using (var palov = await api.Client.DeleteAsync($"/api/cook/menus/{menu.Id}/items/{DishRow(menu, c.Palov).Id}", Ct))
        {
            Assert.Equal(HttpStatusCode.NoContent, palov.StatusCode);
        }

        var afterPalov = await api.GetAsync<MenuResponse>($"/api/cook/menus/{menu.Id}");
        Assert.Equal((DishRow(menu, c.Palov).Id, false, 35_000L), (DishRow(afterPalov, c.Palov).Id, DishRow(afterPalov, c.Palov).Listed, DishRow(afterPalov, c.Palov).Price));

        using (var hidden = await api.Client.DeleteAsync($"/api/cook/menus/{menu.Id}/items/{DishRow(menu, c.Bread).Id}", Ct))
        {
            Assert.Equal(new ProblemCode(HttpStatusCode.Conflict, "set_component"), await SendAsync(hidden));
        }

        using (var setA = await api.Client.DeleteAsync($"/api/cook/menus/{menu.Id}/items/{SetRow(menu, c.SetA).Id}", Ct))
        {
            Assert.Equal(HttpStatusCode.NoContent, setA.StatusCode);
        }

        var afterSet = await api.GetAsync<MenuResponse>($"/api/cook/menus/{menu.Id}");
        Assert.DoesNotContain(afterSet.Items, item => item.DishId == c.Bread); // only set A held bread
        Assert.Contains(afterSet.Items, item => item.DishId == c.Palov); // set B still holds palov
        Assert.Empty(await CompositionAsync(SetRow(menu, c.SetA).Id));

        using (var lagmonRow = await api.Client.DeleteAsync($"/api/cook/menus/{menu.Id}/items/{DishRow(menu, lagmon.Id).Id}", Ct))
        {
            Assert.Equal(HttpStatusCode.NoContent, lagmonRow.StatusCode);
        }

        Assert.DoesNotContain((await api.GetAsync<MenuResponse>($"/api/cook/menus/{menu.Id}")).Items, item => item.DishId == lagmon.Id);
    }

    [Fact]
    public async Task PublishedDelete_SetOrHidden_Returns409()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var c = await CatalogAsync(api);
        var menu = await api.PostAsync<MenuResponse>("/api/cook/menus", Body(Tomorrow, "sets", S(c.SetA, 40_000)));
        await PublishAsync(api, menu.Id);

        using var set = await api.Client.DeleteAsync($"/api/cook/menus/{menu.Id}/items/{SetRow(menu, c.SetA).Id}", Ct);
        using var hidden = await api.Client.DeleteAsync($"/api/cook/menus/{menu.Id}/items/{DishRow(menu, c.Palov).Id}", Ct);

        Assert.Equal(new ProblemCode(HttpStatusCode.Conflict, "menu_published"), await SendAsync(set));
        Assert.Equal(new ProblemCode(HttpStatusCode.Conflict, "menu_published"), await SendAsync(hidden));
    }
    // ---- Copy last (step 5) ----

    [Fact]
    public async Task CopyLast_CopiesModeSetsDishesAndHiddenLimits_NothingSold()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var c = await CatalogAsync(api);
        var lagmon = await SetEndpointsTests.DishAsync(api, "Lag'mon", 30_000);
        var source = await api.PostAsync<MenuResponse>("/api/cook/menus", Body(
            Tomorrow, "mixed", S(c.SetA, 39_000, 10), D(lagmon.Id, 31_000, 7), D(c.Palov, 0, 20, listed: false)));
        await PublishAsync(api, source.Id);
        await SetSoldAsync(SetRow(source, c.SetA).Id, 3);
        await SetSoldAsync(DishRow(source, c.Palov).Id, 3);
        await api.PatchAsync<MenuItemResponse>($"/api/cook/menus/{source.Id}/items/{DishRow(source, lagmon.Id).Id}", new { soldOut = true });

        var copy = (await api.PostAsync<CopiedMenuResponse>("/api/cook/menus/copy-last", new { date = Tomorrow.AddDays(1) })).Menu;

        Assert.Equal((MenuSellMode.Mixed, MenuStatus.Draft), (copy.SellMode, copy.Status));
        var set = SetRow(copy, c.SetA);
        Assert.Equal((39_000L, (int?)10, 0, false), (set.Price, set.PortionLimit, set.SoldCount, set.SoldOut));
        Assert.Equal([c.Palov, c.Bread], set.Components.Select(component => component.DishId));
        var lagmonRow = DishRow(copy, lagmon.Id);
        Assert.Equal((true, 31_000L, (int?)7, false), (lagmonRow.Listed, lagmonRow.Price, lagmonRow.PortionLimit, lagmonRow.SoldOut));
        var palov = DishRow(copy, c.Palov);
        Assert.Equal((false, (int?)20, 0), (palov.Listed, palov.PortionLimit, palov.SoldCount));
        Assert.False(DishRow(copy, c.Bread).Listed);
    }

    [Fact]
    public async Task CopyLast_TakesTheCurrentComposition_DropsArchivedSetsAndSetsWithArchivedDishes()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var c = await CatalogAsync(api);
        var tea = await SetEndpointsTests.DishAsync(api, "Choy", 3_000, "drink");
        var withTea = await api.PostAsync<SetResponse>("/api/cook/sets", SetEndpointsTests.SetBody("Choyli", 10_000, (c.Palov, 1), (tea.Id, 1)));
        var source = await api.PostAsync<MenuResponse>("/api/cook/menus", Body(Tomorrow, "sets", S(c.SetA, 40_000), S(c.SetB, 42_000), S(withTea.Id, 10_000)));
        await api.PostAsync<SetResponse>($"/api/cook/sets/{c.SetB}/archive", new { });
        await api.PostAsync<DishResponse>($"/api/cook/dishes/{tea.Id}/archive", new { });
        await api.PutAsync<SetResponse>($"/api/cook/sets/{c.SetA}", SetEndpointsTests.SetBody("Tushlik set", 40_000, (c.Palov, 1), (c.Bread, 3)));

        var copy = (await api.PostAsync<CopiedMenuResponse>("/api/cook/menus/copy-last", new { date = Tomorrow.AddDays(1) })).Menu;

        Assert.Equal([c.SetA], copy.Items.Where(item => item.Kind == MenuItemKind.Set).Select(item => item.SetId!.Value));
        Assert.Equal(3, SetRow(copy, c.SetA).Components.Single(component => component.DishId == c.Bread).Qty);
        Assert.DoesNotContain(copy.Items, item => item.DishId == c.Salad || item.DishId == tea.Id);
        Assert.Equal(source.Items.Count(item => item.DishId == c.Palov), copy.Items.Count(item => item.DishId == c.Palov));
    }

    [Fact]
    public async Task CopyLast_ResultNotSuitingTheMode_StaysADraft_PublishRefuses()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var c = await CatalogAsync(api);
        var lagmon = await SetEndpointsTests.DishAsync(api, "Lag'mon", 30_000);
        await api.PostAsync<MenuResponse>("/api/cook/menus", Body(Tomorrow, "mixed", S(c.SetA, 40_000), D(lagmon.Id, 30_000)));
        await api.PostAsync<DishResponse>($"/api/cook/dishes/{lagmon.Id}/archive", new { });

        var copy = (await api.PostAsync<CopiedMenuResponse>("/api/cook/menus/copy-last", new { date = Tomorrow.AddDays(1) })).Menu;

        Assert.Equal((MenuSellMode.Mixed, MenuStatus.Draft), (copy.SellMode, copy.Status));
        Assert.DoesNotContain(copy.Items, item => item.DishId == lagmon.Id);
        using var publish = await api.Client.PostAsJsonAsync($"/api/cook/menus/{copy.Id}/publish", new { groupIds = Array.Empty<long>() }, CookApi.Json, Ct);
        Assert.Equal(new ProblemCode(HttpStatusCode.BadRequest, "mixed_needs_both"), await SendAsync(publish));
    }

    [Fact]
    public async Task CopyLast_NothingLeftToSell_Returns400NoItems_NoDraft()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var c = await CatalogAsync(api);
        await api.PostAsync<MenuResponse>("/api/cook/menus", Body(Tomorrow, "sets", S(c.SetA, 40_000)));
        await api.PostAsync<SetResponse>($"/api/cook/sets/{c.SetA}/archive", new { });

        using var copy = await api.Client.PostAsJsonAsync("/api/cook/menus/copy-last", new { date = Tomorrow.AddDays(1) }, CookApi.Json, Ct);

        Assert.Equal(new ProblemCode(HttpStatusCode.BadRequest, "no_items"), await SendAsync(copy));
        Assert.Single(await api.GetAsync<List<MenuListItem>>("/api/cook/menus"));
    }

    /// <summary>A draft with no rows, as one saved before a menu had to sell something.</summary>
    internal async Task<MenuResponse> EmptyDraftAsync(CookApi api, DateOnly date, MenuSellMode mode)
    {
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
            var menu = new DailyMenu
            {
                CookId = api.Cook.CookId,
                Date = date,
                DeadlineAt = new DateTimeOffset(date.ToDateTime(new TimeOnly(11, 0)), TimeSpan.FromHours(5)).ToUniversalTime(),
                SellMode = mode,
            };
            db.DailyMenus.Add(menu);
            await db.SaveChangesAsync(Ct);
            return await api.GetAsync<MenuResponse>($"/api/cook/menus/{menu.Id}");
        }
    }
}
