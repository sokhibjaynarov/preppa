using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Cooks;
using Preppa.Api.Tests.Impersonation;
using Preppa.Api.Tests.Seed;
using Preppa.Domain;
using Preppa.Domain.Menus;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;
using static Preppa.Api.Tests.Cooks.MenuSetsTests;

namespace Preppa.Api.Tests.Cooks;

/// <summary>
/// "Taom yo'q bo'lsa menyu yaratilmaydi" (spec <c>docs/superpowers/specs/2026-12-16-menu-requires-dishes.md</c>): a cook
/// with no active dish gets 400 <c>no_dishes</c>; a menu with no dish or set sold gets 400 <c>no_items</c> on create, save,
/// copy and publish; never a 5xx, and no empty draft is written.
/// </summary>
public sealed class MenuRequiresDishesTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => CookApi.Ct;

    private static DateOnly Tomorrow => TashkentTime.Today(DateTimeOffset.UtcNow).AddDays(1);

    private static async Task<ProblemCode> SendAsync(Task<HttpResponseMessage> request)
    {
        using var response = await request;
        return new(response.StatusCode, await DishEndpointsTests.CodeAsync(response));
    }

    private static Task<ProblemCode> CreateAsync(CookApi api, object body) =>
        SendAsync(api.Client.PostAsJsonAsync("/api/cook/menus", body, CookApi.Json, Ct));

    private static Task<ProblemCode> CopyAsync(CookApi api, DateOnly date) =>
        SendAsync(api.Client.PostAsJsonAsync("/api/cook/menus/copy-last", new { date }, CookApi.Json, Ct));

    private static Task<ProblemCode> PublishAsync(CookApi api, long menuId) =>
        SendAsync(api.Client.PostAsJsonAsync($"/api/cook/menus/{menuId}/publish", new { groupIds = Array.Empty<long>() }, CookApi.Json, Ct));

    private async Task<int> MenuCountAsync(long cookId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        return await db.DailyMenus.IgnoreQueryFilters().CountAsync(menu => menu.CookId == cookId, Ct);
    }

    private static readonly ProblemCode NoDishes = new(HttpStatusCode.BadRequest, "no_dishes");

    private static readonly ProblemCode NoItems = new(HttpStatusCode.BadRequest, "no_items");

    // ---- POST /api/cook/menus ----

    [Fact]
    public async Task Create_CookWithNoDish_Returns400NoDishes_AndWritesNothing()
    {
        using var api = await CookApi.CreateAsync(fixture);

        Assert.Equal(NoDishes, await CreateAsync(api, MenuEndpointsTests.MenuBody(Tomorrow)));
        Assert.Equal(NoDishes, await CreateAsync(api, new { date = Tomorrow, deadline = "11:00" })); // items left out
        Assert.Equal(0, await MenuCountAsync(api.Cook.CookId));
    }

    [Fact]
    public async Task Create_OnlyArchivedDishes_Returns400NoDishes()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var plov = await MenuEndpointsTests.DishAsync(api, "Plov", 30_000);
        await api.PostAsync<DishResponse>($"/api/cook/dishes/{plov.Id}/archive", new { });

        Assert.Equal(NoDishes, await CreateAsync(api, MenuEndpointsTests.MenuBody(Tomorrow)));
        Assert.Equal(0, await MenuCountAsync(api.Cook.CookId));
    }

    [Fact]
    public async Task Create_DishesButNoneSold_Returns400NoItems_AndWritesNothing()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var c = await CatalogAsync(api);

        Assert.Equal(NoItems, await CreateAsync(api, MenuEndpointsTests.MenuBody(Tomorrow)));
        Assert.Equal(NoItems, await CreateAsync(api, new { date = Tomorrow, deadline = "11:00" }));
        Assert.Equal(NoItems, await CreateAsync(api, Body(Tomorrow, "sets")));
        Assert.Equal(NoItems, await CreateAsync(api, Body(Tomorrow, "mixed")));
        // Only a hidden portion row (no set chosen): nothing is sold.
        Assert.Equal(NoItems, await CreateAsync(api, Body(Tomorrow, "sets", D(c.Palov, 0, 20, listed: false))));
        Assert.Equal(0, await MenuCountAsync(api.Cook.CookId));
    }

    [Fact]
    public async Task Create_ADishOrASet_StillWorks()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var c = await CatalogAsync(api);

        var separate = await api.PostAsync<MenuResponse>("/api/cook/menus", Body(Tomorrow, null, D(c.Palov, 35_000)));
        var sets = await api.PostAsync<MenuResponse>("/api/cook/menus", Body(Tomorrow.AddDays(1), "sets", S(c.SetA, 40_000)));
        var mixed = await api.PostAsync<MenuResponse>("/api/cook/menus", Body(Tomorrow.AddDays(2), "mixed", S(c.SetA, 40_000), D(c.Salad, 8_000)));

        Assert.Equal(MenuStatus.Open, (await api.PostAsync<MenuResponse>($"/api/cook/menus/{separate.Id}/publish", new { groupIds = Array.Empty<long>() })).Status);
        Assert.Equal(MenuStatus.Open, (await api.PostAsync<MenuResponse>($"/api/cook/menus/{sets.Id}/publish", new { groupIds = Array.Empty<long>() })).Status);
        Assert.Equal(MenuStatus.Open, (await api.PostAsync<MenuResponse>($"/api/cook/menus/{mixed.Id}/publish", new { groupIds = Array.Empty<long>() })).Status);
    }

    [Fact]
    public async Task Create_AnotherCooksDishDoesNotCount()
    {
        using var mine = await CookApi.CreateAsync(fixture);
        using var other = await CookApi.CreateAsync(fixture);
        await MenuEndpointsTests.DishAsync(other, "Plov", 30_000);

        Assert.Equal(NoDishes, await CreateAsync(mine, MenuEndpointsTests.MenuBody(Tomorrow)));
        Assert.Equal(0, await MenuCountAsync(mine.Cook.CookId));
    }

    // ---- PUT /api/cook/menus/{id} ----

    [Fact]
    public async Task Update_EmptyingADraft_Returns400NoItems_AndKeepsItsItems()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var draft = await MenuEndpointsTests.DraftAsync(api);

        var emptied = await SendAsync(api.Client.PutAsJsonAsync($"/api/cook/menus/{draft.Id}", MenuEndpointsTests.MenuBody(Tomorrow), CookApi.Json, Ct));
        var noItems = await SendAsync(api.Client.PutAsJsonAsync($"/api/cook/menus/{draft.Id}", new { date = Tomorrow, deadline = "11:00" }, CookApi.Json, Ct));

        Assert.Equal((NoItems, NoItems), (emptied, noItems));
        var after = await api.GetAsync<MenuResponse>($"/api/cook/menus/{draft.Id}");
        Assert.Equal(draft.Items.Select(item => item.DishId), after.Items.Select(item => item.DishId));
    }

    // ---- POST /api/cook/menus/copy-last ----

    [Fact]
    public async Task CopyLast_AllDishesArchived_Returns400NoDishes()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var draft = await MenuEndpointsTests.DraftAsync(api);
        await api.PostAsync<DishResponse>($"/api/cook/dishes/{draft.Items[0].DishId}/archive", new { });

        Assert.Equal(NoDishes, await CopyAsync(api, Tomorrow.AddDays(1)));
        Assert.Equal(1, await MenuCountAsync(api.Cook.CookId));
    }

    [Fact]
    public async Task CopyLast_NothingLeftToCopy_Returns400NoItems()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var draft = await MenuEndpointsTests.DraftAsync(api);
        await api.PostAsync<DishResponse>($"/api/cook/dishes/{draft.Items[0].DishId}/archive", new { });
        await MenuEndpointsTests.DishAsync(api, "Lag'mon", 30_000); // an active dish that was not on the copied menu

        Assert.Equal(NoItems, await CopyAsync(api, Tomorrow.AddDays(1)));
        Assert.Equal(1, await MenuCountAsync(api.Cook.CookId));
    }

    // ---- POST /api/cook/menus/{id}/publish ----

    [Fact]
    public async Task Publish_EveryDishOnTheDraftArchived_Returns400NoItems()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var draft = await MenuEndpointsTests.DraftAsync(api);
        await MenuEndpointsTests.DishAsync(api, "Lag'mon", 30_000);
        await api.PostAsync<DishResponse>($"/api/cook/dishes/{draft.Items[0].DishId}/archive", new { });

        Assert.Equal(NoItems, await PublishAsync(api, draft.Id));
        Assert.Equal(MenuStatus.Draft, (await api.GetAsync<MenuResponse>($"/api/cook/menus/{draft.Id}")).Status);
    }

    [Fact]
    public async Task Publish_TheOnlySetArchived_Returns400NoItems()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var c = await CatalogAsync(api);
        var draft = await api.PostAsync<MenuResponse>("/api/cook/menus", Body(Tomorrow, "sets", S(c.SetA, 40_000)));
        await api.PostAsync<SetResponse>($"/api/cook/sets/{c.SetA}/archive", new { });

        Assert.Equal(NoItems, await PublishAsync(api, draft.Id));
    }

    [Fact]
    public async Task Publish_ASetWhoseDishWasArchived_Returns400NoItems()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var c = await CatalogAsync(api);
        var draft = await api.PostAsync<MenuResponse>("/api/cook/menus", Body(Tomorrow, "sets", S(c.SetA, 40_000)));
        await api.PostAsync<DishResponse>($"/api/cook/dishes/{c.Bread}/archive", new { });

        Assert.Equal(NoItems, await PublishAsync(api, draft.Id));
    }

    [Fact]
    public async Task Publish_OneOfTwoDishesArchived_StillPublishes()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var plov = await MenuEndpointsTests.DishAsync(api, "Plov", 30_000);
        var salad = await MenuEndpointsTests.DishAsync(api, "Salat", 12_000);
        var draft = await api.PostAsync<MenuResponse>("/api/cook/menus", MenuEndpointsTests.MenuBody(Tomorrow, (plov.Id, 30_000, null), (salad.Id, 12_000, null)));
        await api.PostAsync<DishResponse>($"/api/cook/dishes/{salad.Id}/archive", new { });

        Assert.Equal(MenuStatus.Open, (await api.PostAsync<MenuResponse>($"/api/cook/menus/{draft.Id}/publish", new { groupIds = Array.Empty<long>() })).Status);
    }

    // ---- GET /api/cook/menus/{id}: the archived mark ----

    [Fact]
    public async Task Get_MarksTheRowsThePublishCheckSkips_AsArchived()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var c = await CatalogAsync(api);
        var draft = await api.PostAsync<MenuResponse>(
            "/api/cook/menus", Body(Tomorrow, "mixed", S(c.SetA, 40_000), S(c.SetB, 42_000), D(c.Salad, 8_000)));
        await api.PostAsync<DishResponse>($"/api/cook/dishes/{c.Bread}/archive", new { }); // set A holds Non
        await api.PostAsync<SetResponse>($"/api/cook/sets/{c.SetB}/archive", new { });
        await api.PostAsync<DishResponse>($"/api/cook/dishes/{c.Salad}/archive", new { });

        var menu = await api.GetAsync<MenuResponse>($"/api/cook/menus/{draft.Id}");

        Assert.True(Assert.Single(menu.Items, item => item.SetId == c.SetA).Archived);
        Assert.True(Assert.Single(menu.Items, item => item.SetId == c.SetB).Archived);
        Assert.True(Assert.Single(menu.Items, item => item.DishId == c.Salad && item.Listed).Archived);
        Assert.False(Assert.Single(menu.Items, item => item.DishId == c.Palov).Archived); // a hidden row of a live dish
        Assert.Equal(NoItems, await PublishAsync(api, draft.Id));

        await api.PostAsync<DishResponse>($"/api/cook/dishes/{c.Bread}/restore", new { });
        var restored = await api.GetAsync<MenuResponse>($"/api/cook/menus/{draft.Id}");
        Assert.False(Assert.Single(restored.Items, item => item.SetId == c.SetA).Archived);
    }

    /// <summary>A published menu keeps selling what is archived afterwards, so a mark there would tell the cook the opposite.</summary>
    [Fact]
    public async Task Get_APublishedMenu_MarksNothing_ItsRowsStayOnSale()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var c = await CatalogAsync(api);
        var draft = await api.PostAsync<MenuResponse>("/api/cook/menus", Body(Tomorrow, "mixed", S(c.SetA, 40_000), D(c.Salad, 8_000)));
        await api.PostAsync<MenuResponse>($"/api/cook/menus/{draft.Id}/publish", new { groupIds = Array.Empty<long>() });
        await api.PostAsync<DishResponse>($"/api/cook/dishes/{c.Bread}/archive", new { }); // set A holds Non
        await api.PostAsync<DishResponse>($"/api/cook/dishes/{c.Salad}/archive", new { });

        var menu = await api.GetAsync<MenuResponse>($"/api/cook/menus/{draft.Id}");

        Assert.Equal(MenuStatus.Open, menu.Status);
        Assert.DoesNotContain(menu.Items, item => item.Archived);
        var salad = Assert.Single(menu.Items, item => item.DishId == c.Salad && item.Listed);
        var patched = await api.PatchAsync<MenuItemResponse>($"/api/cook/menus/{draft.Id}/items/{salad.Id}", new { portionLimit = 5 });
        Assert.False(patched.Archived);
    }

    // ---- "Oshpaz nomidan kirish" ----

    [Fact]
    public async Task Impersonation_WritingSession_GetsTheSameRules_ReadOnlyIsRefused()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var impersonation = ImpersonationApi.For(fixture);
        var owner = await impersonation.AdminAsync(AdminRole.Owner);
        var support = await impersonation.AdminAsync(AdminRole.Support);
        var write = await impersonation.SessionAsync(owner, cook.CookId, write: true);
        var read = await impersonation.SessionAsync(support, cook.CookId);
        var body = new { date = Tomorrow, deadline = "11:00", items = Array.Empty<object>() };

        var readOnly = await impersonation.PostAsync(read.Token, "/api/cook/menus", body);
        var noDishes = await impersonation.PostAsync(write.Token, "/api/cook/menus", body);
        var dish = await impersonation.PostAsync(write.Token, "/api/cook/dishes", new { name = "Osh", category = "second_course", price = 40_000 });
        var noItems = await impersonation.PostAsync(write.Token, "/api/cook/menus", body);

        Assert.Equal((HttpStatusCode.Forbidden, "impersonation_read_only"), (readOnly.Status, readOnly.Code));
        Assert.Equal((HttpStatusCode.BadRequest, "no_dishes"), (noDishes.Status, noDishes.Code));
        Assert.Equal(HttpStatusCode.Created, dish.Status);
        Assert.Equal((HttpStatusCode.BadRequest, "no_items"), (noItems.Status, noItems.Code));
        Assert.Equal(0, await MenuCountAsync(cook.CookId));
    }
}
