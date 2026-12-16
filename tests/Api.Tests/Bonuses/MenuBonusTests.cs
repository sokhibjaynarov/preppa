using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Cooks;
using Preppa.Api.Telegram.MenuPosts;
using Preppa.Api.Tests.Cooks;
using Preppa.Domain;
using Preppa.Infrastructure.Persistence;
using static Preppa.Api.Tests.Bonuses.BonusTestKit;

namespace Preppa.Api.Tests.Bonuses;

/// <summary>
/// Bonuses on a menu (SPEC "Har bir taomga bonus" §1.7–1.13, items 6–14): per row <c>bonusIds</c> (null: from the last
/// menu, [] none), validation, the draft PUT rewrite, <c>bonus-defaults</c>, copy-last, the publish dropping archived
/// links, adding to an open menu, and frozen after publishing.
/// </summary>
public sealed class MenuBonusTests(ApiPostgresFixture fixture)
{
    private static DateOnly Day(int offset) => TashkentTime.Today(DateTimeOffset.UtcNow).AddDays(offset);

    private static object Dish(long dishId, long price, long[]? bonusIds = null, bool? listed = null) =>
        new { dishId, price, portionLimit = (int?)null, listed, bonusIds };

    private static object Set(long setId, long price, long[]? bonusIds = null) => new { setId, price, bonusIds };

    private static object Body(DateOnly date, string? sellMode, params object[] items) =>
        new { date = date.ToString("yyyy-MM-dd"), deadline = "11:00", deliveryFrom = "12:30", deliveryTo = "13:30", sellMode, items };

    private sealed record Kit(CookApi Api, MenuSetsTests.Catalog C, long Non, long Salat, long Qahva);

    private async Task<Kit> KitAsync()
    {
        var api = await CookApi.CreateAsync(fixture);
        var c = await MenuSetsTests.CatalogAsync(api);
        var non = await CreateAsync(api, "Non");
        var salat = await CreateAsync(api, "Salat");
        var qahva = await CreateAsync(api, "Qahva");
        return new Kit(api, c, non.Id, salat.Id, qahva.Id);
    }

    private static Task<JsonNode> CreateMenuAsync(CookApi api, object body) => SendJsonAsync(api.Client, HttpMethod.Post, "/api/cook/menus", body);

    private static Task<JsonNode> PublishAsync(CookApi api, long menuId) =>
        SendJsonAsync(api.Client, HttpMethod.Post, $"/api/cook/menus/{menuId}/publish", new { groupIds = Array.Empty<long>() });

    private static long IdOf(JsonNode node) => node["id"]!.GetValue<long>();

    private static async Task<(HttpStatusCode Status, string Body)> TryAsync(Task<HttpResponseMessage> send)
    {
        using var response = await send;
        return (response.StatusCode, await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Create_BonusIdsKeptInOrder_EmptyListNone_GetShowsThem()
    {
        var k = await KitAsync();
        using var api = k.Api;
        var lagmon = await SetEndpointsTests.DishAsync(api, "Lag'mon", 30_000);

        var created = await CreateMenuAsync(api, Body(Day(1), null,
            Dish(k.C.Palov, 35_000, [k.Qahva, k.Non]), Dish(lagmon.Id, 30_000, [])));

        Assert.Equal(["Qahva", "Non"], Names(Row(created, dishId: k.C.Palov)["bonuses"]));
        Assert.Equal([k.Qahva, k.Non], Ids(Row(created, dishId: k.C.Palov)["bonuses"]));
        Assert.Empty(Names(Row(created, dishId: lagmon.Id)["bonuses"]));
        var loaded = await JsonAsync(api.Client, $"/api/cook/menus/{IdOf(created)}");
        Assert.Equal(["Qahva", "Non"], Names(Row(loaded, dishId: k.C.Palov)["bonuses"]));
        Assert.False(Row(loaded, dishId: k.C.Palov)["bonuses"]![0]!["archived"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Create_Validation_Count_Duplicate_Unknown_Archived_Hidden()
    {
        var k = await KitAsync();
        using var api = k.Api;
        var other = await CookApi.CreateAsync(fixture);
        var foreign = await CreateAsync(other, "Begona");
        var extra = new List<long>();
        for (var i = 0; i < 3; i++)
        {
            extra.Add((await CreateAsync(api, $"Ortiq {i}")).Id);
        }

        var kompot = await CreateAsync(api, "Kompot");
        await api.PostAsync<BonusDto>($"/api/cook/bonuses/{kompot.Id}/archive", new { });

        long[] six = [k.Non, k.Salat, k.Qahva, .. extra];
        var tooMany = await TryAsync(api.Client.PostAsJsonAsync("/api/cook/menus", Body(Day(1), null, Dish(k.C.Palov, 35_000, six)), CookApi.Json, Ct));
        var twice = await TryAsync(api.Client.PostAsJsonAsync("/api/cook/menus", Body(Day(1), null, Dish(k.C.Palov, 35_000, [k.Non, k.Non])), CookApi.Json, Ct));
        var unknown = await TryAsync(api.Client.PostAsJsonAsync("/api/cook/menus", Body(Day(1), null, Dish(k.C.Palov, 35_000, [foreign.Id])), CookApi.Json, Ct));
        var archived = await TryAsync(api.Client.PostAsJsonAsync("/api/cook/menus", Body(Day(1), null, Dish(k.C.Palov, 35_000, [kompot.Id])), CookApi.Json, Ct));
        var hidden = await TryAsync(api.Client.PostAsJsonAsync("/api/cook/menus", Body(Day(1), "sets",
            Set(k.C.SetA, 40_000), Dish(k.C.Palov, 0, [k.Non], listed: false)), CookApi.Json, Ct));

        Assert.Equal(HttpStatusCode.BadRequest, tooMany.Status);
        Assert.Contains("bonusIds", tooMany.Body);
        Assert.Equal(HttpStatusCode.BadRequest, twice.Status);
        Assert.Contains("bonusIds", twice.Body);
        Assert.Equal(HttpStatusCode.BadRequest, unknown.Status);
        Assert.Contains("bonus_not_found", unknown.Body);
        Assert.Equal(HttpStatusCode.BadRequest, archived.Status);
        Assert.Contains("bonus_archived", archived.Body);
        Assert.Equal(HttpStatusCode.BadRequest, hidden.Status);
        Assert.Contains("bonusIds", hidden.Body);
        other.Dispose();
    }

    [Fact]
    public async Task Sets_TakeTheirOwnBonuses_HiddenRowsNone()
    {
        var k = await KitAsync();
        using var api = k.Api;

        var menu = await CreateMenuAsync(api, Body(Day(1), "mixed",
            Set(k.C.SetA, 40_000, [k.Qahva]), Dish(k.C.Salad, 8_000, [k.Non])));

        Assert.Equal(["Qahva"], Names(Row(menu, setId: k.C.SetA)["bonuses"]));
        Assert.Equal(["Non"], Names(Row(menu, dishId: k.C.Salad)["bonuses"]));
        Assert.Empty(Names(Row(menu, dishId: k.C.Palov)["bonuses"])); // the set's hidden component row
        Assert.Empty(Names(Row(menu, dishId: k.C.Bread)["bonuses"]));
    }

    [Fact]
    public async Task NullBonusIds_TakeTheLastEarlierMenusChoice_NeverOnAMenuNone()
    {
        var k = await KitAsync();
        using var api = k.Api;
        var lagmon = await SetEndpointsTests.DishAsync(api, "Lag'mon", 30_000);
        await CreateMenuAsync(api, Body(Day(1), null, Dish(k.C.Palov, 35_000, [k.Qahva])));
        await CreateMenuAsync(api, Body(Day(2), null, Dish(k.C.Palov, 35_000, [k.Non, k.Salat])));
        await CreateMenuAsync(api, Body(Day(6), null, Dish(k.C.Palov, 35_000, [k.Salat]))); // later than the new menu: not used

        var menu = await CreateMenuAsync(api, Body(Day(4), null, Dish(k.C.Palov, 35_000), Dish(lagmon.Id, 30_000)));

        Assert.Equal(["Non", "Salat"], Names(Row(menu, dishId: k.C.Palov)["bonuses"]));
        Assert.Empty(Names(Row(menu, dishId: lagmon.Id)["bonuses"]));

        var defaults = await JsonAsync(api.Client, $"/api/cook/bonus-defaults?date={Day(4):yyyy-MM-dd}");
        Assert.Equal([k.Non, k.Salat], defaults["dishes"]![k.C.Palov.ToString(System.Globalization.CultureInfo.InvariantCulture)]!.AsArray().Select(id => id!.GetValue<long>()));
        Assert.Null(defaults["dishes"]![lagmon.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
    }

    [Fact]
    public async Task Defaults_SkipArchivedBonuses_AndCoverSets()
    {
        var k = await KitAsync();
        using var api = k.Api;
        await CreateMenuAsync(api, Body(Day(1), "mixed", Set(k.C.SetA, 40_000, [k.Qahva, k.Non]), Dish(k.C.Salad, 8_000, [k.Salat])));
        await api.PostAsync<BonusDto>($"/api/cook/bonuses/{k.Qahva}/archive", new { });

        var defaults = await JsonAsync(api.Client, $"/api/cook/bonus-defaults?date={Day(3):yyyy-MM-dd}");

        Assert.Equal([k.Non], defaults["sets"]![k.C.SetA.ToString(System.Globalization.CultureInfo.InvariantCulture)]!.AsArray().Select(id => id!.GetValue<long>()));
        Assert.Equal([k.Salat], defaults["dishes"]![k.C.Salad.ToString(System.Globalization.CultureInfo.InvariantCulture)]!.AsArray().Select(id => id!.GetValue<long>()));
    }

    [Fact]
    public async Task DraftPut_RewritesLinks_NoOrphans_AlreadyLinkedArchivedMayStay_NewArchivedRefused()
    {
        var k = await KitAsync();
        using var api = k.Api;
        var menu = await CreateMenuAsync(api, Body(Day(1), null, Dish(k.C.Palov, 35_000, [k.Non, k.Qahva]), Dish(k.C.Salad, 8_000, [k.Salat])));
        var id = IdOf(menu);
        await api.PostAsync<BonusDto>($"/api/cook/bonuses/{k.Qahva}/archive", new { });
        var kompot = await CreateAsync(api, "Kompot");
        await api.PostAsync<BonusDto>($"/api/cook/bonuses/{kompot.Id}/archive", new { });

        var loaded = await JsonAsync(api.Client, $"/api/cook/menus/{id}");
        Assert.True(Row(loaded, dishId: k.C.Palov)["bonuses"]![1]!["archived"]!.GetValue<bool>());

        var updated = await SendJsonAsync(api.Client, HttpMethod.Put, $"/api/cook/menus/{id}", Body(Day(1), null, Dish(k.C.Palov, 35_000, [k.Qahva, k.Non])));
        var refused = await TryAsync(api.Client.PutAsJsonAsync($"/api/cook/menus/{id}", Body(Day(1), null, Dish(k.C.Palov, 35_000, [kompot.Id])), CookApi.Json, Ct));

        Assert.Equal(["Qahva", "Non"], Names(Row(updated, dishId: k.C.Palov)["bonuses"]));
        Assert.Equal(2, await CountAsync(fixture.Services,
            $"SELECT count(*)::int AS \"Value\" FROM menu_item_bonuses b JOIN daily_menu_items i ON i.id = b.menu_item_id WHERE i.menu_id = {id}"));
        Assert.Equal(0, await CountAsync(fixture.Services,
            $"SELECT count(*)::int AS \"Value\" FROM menu_item_bonuses b WHERE b.cook_id = {api.Cook.CookId} AND NOT EXISTS (SELECT 1 FROM daily_menu_items i WHERE i.id = b.menu_item_id)"));
        Assert.Equal(HttpStatusCode.BadRequest, refused.Status);
        Assert.Contains("bonus_archived", refused.Body);
    }

    [Fact]
    public async Task Publish_DropsArchivedLinks()
    {
        var k = await KitAsync();
        using var api = k.Api;
        var menu = await CreateMenuAsync(api, Body(Day(1), null, Dish(k.C.Palov, 35_000, [k.Non, k.Qahva])));
        await api.PostAsync<BonusDto>($"/api/cook/bonuses/{k.Qahva}/archive", new { });

        var published = await PublishAsync(api, IdOf(menu));

        Assert.Equal(["Non"], Names(Row(published, dishId: k.C.Palov)["bonuses"]));
    }

    [Fact]
    public async Task ScheduledMenu_BonusArchivedWhileWaiting_DroppedWhenItOpens()
    {
        var k = await KitAsync();
        using var api = k.Api;
        var menu = await CreateMenuAsync(api, Body(Day(1), null, Dish(k.C.Palov, 35_000, [k.Non, k.Qahva])));
        var publishAt = DateTimeOffset.UtcNow.AddHours(1);
        await SendJsonAsync(api.Client, HttpMethod.Post, $"/api/cook/menus/{IdOf(menu)}/publish", new { groupIds = Array.Empty<long>(), publishAt });
        await api.PostAsync<BonusDto>($"/api/cook/bonuses/{k.Qahva}/archive", new { });
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
            await db.Database.ExecuteSqlAsync(
                $"UPDATE daily_menus SET publish_at = now() - interval '1 minute' WHERE id = {IdOf(menu)} AND cook_id = {api.Cook.CookId}", Ct);
        }

        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<MenuPostSender>().OpenScheduledAsync(IdOf(menu), Ct);
        }

        var opened = await JsonAsync(api.Client, $"/api/cook/menus/{IdOf(menu)}");
        Assert.Equal("open", opened["status"]!.GetValue<string>());
        Assert.Equal(["Non"], Names(Row(opened, dishId: k.C.Palov)["bonuses"]));
    }

    [Fact]
    public async Task CopyLast_CopiesEachRowsBonuses_ArchivedDropped()
    {
        var k = await KitAsync();
        using var api = k.Api;
        await CreateMenuAsync(api, Body(Day(1), "mixed", Set(k.C.SetA, 40_000, [k.Salat]), Dish(k.C.Salad, 8_000, [k.Non, k.Qahva])));
        await api.PostAsync<BonusDto>($"/api/cook/bonuses/{k.Qahva}/archive", new { });

        var copied = await SendJsonAsync(api.Client, HttpMethod.Post, "/api/cook/menus/copy-last", new { date = Day(2).ToString("yyyy-MM-dd") });

        Assert.Equal(["Salat"], Names(Row(copied["menu"]!, setId: k.C.SetA)["bonuses"]));
        Assert.Equal(["Non"], Names(Row(copied["menu"]!, dishId: k.C.Salad)["bonuses"]));
    }

    [Fact]
    public async Task AddToOpenMenu_NullTakesLastChoice_ExplicitListKept()
    {
        var k = await KitAsync();
        using var api = k.Api;
        var lagmon = await SetEndpointsTests.DishAsync(api, "Lag'mon", 30_000);
        await CreateMenuAsync(api, Body(Day(1), null, Dish(lagmon.Id, 30_000, [k.Non, k.Salat])));
        var open = await CreateMenuAsync(api, Body(Day(2), null, Dish(k.C.Palov, 35_000, [])));
        await PublishAsync(api, IdOf(open));

        var added = await SendJsonAsync(api.Client, HttpMethod.Post, $"/api/cook/menus/{IdOf(open)}/items", Dish(lagmon.Id, 30_000));
        var explicitly = await SendJsonAsync(api.Client, HttpMethod.Post, $"/api/cook/menus/{IdOf(open)}/items", Dish(k.C.Salad, 8_000, [k.Qahva]));

        Assert.Equal(["Non", "Salat"], Names(added["bonuses"]));
        Assert.Equal(["Qahva"], Names(explicitly["bonuses"]));
    }

    [Fact]
    public async Task Patch_DoesNotChangeBonuses()
    {
        var k = await KitAsync();
        using var api = k.Api;
        var menu = await CreateMenuAsync(api, Body(Day(1), null, Dish(k.C.Palov, 35_000, [k.Non])));
        var rowId = IdOf(Row(menu, dishId: k.C.Palov));

        var patched = await SendJsonAsync(api.Client, HttpMethod.Patch, $"/api/cook/menus/{IdOf(menu)}/items/{rowId}", new { price = 36_000, bonusIds = Array.Empty<long>() });

        Assert.Equal(36_000, patched["price"]!.GetValue<long>());
        Assert.Equal(["Non"], Names(patched["bonuses"]));
    }

    [Fact]
    public async Task DeleteDraftRow_RemovesItsLinks()
    {
        var k = await KitAsync();
        using var api = k.Api;
        var menu = await CreateMenuAsync(api, Body(Day(1), null, Dish(k.C.Palov, 35_000, [k.Non]), Dish(k.C.Salad, 8_000, [k.Salat])));
        var rowId = IdOf(Row(menu, dishId: k.C.Palov));

        using var response = await api.Client.DeleteAsync($"/api/cook/menus/{IdOf(menu)}/items/{rowId}", Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(0, await CountAsync(fixture.Services, $"SELECT count(*)::int AS \"Value\" FROM menu_item_bonuses WHERE menu_item_id = {rowId}"));
    }
}
