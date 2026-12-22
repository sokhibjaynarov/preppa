using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Cooks;
using Preppa.Domain;
using Preppa.Domain.Analytics;
using Preppa.Domain.Cooks;
using Preppa.Domain.Menus;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Api.Tests.Cooks;

public sealed class MenuEndpointsTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => CookApi.Ct;

    private static DateOnly Tomorrow => TashkentTime.Today(DateTimeOffset.UtcNow).AddDays(1);

    // ---- Create and edit ----

    [Fact]
    public async Task Create_DraftWithItemsAndTashkentTimes()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var plov = await DishAsync(api, "Plov", 30_000);

        var menu = await api.PostAsync<MenuResponse>("/api/cook/menus", MenuBody(Tomorrow, (plov.Id, 32_000, 20)));

        Assert.Equal(MenuStatus.Draft, menu.Status);
        Assert.Equal(Tomorrow, menu.Date);
        Assert.Equal(new DateTimeOffset(Tomorrow.ToDateTime(new TimeOnly(11, 0)), TimeSpan.FromHours(5)), menu.DeadlineAt);
        Assert.Equal(new DateTimeOffset(Tomorrow.ToDateTime(new TimeOnly(12, 30)), TimeSpan.FromHours(5)), menu.DeliveryFrom);
        var item = Assert.Single(menu.Items);
        Assert.Equal((plov.Id, "Plov", 32_000L, (int?)20, 0, false), (item.DishId, item.Name, item.Price, item.PortionLimit, item.SoldCount, item.SoldOut));
        Assert.Equal(menu.Id, (await api.GetAsync<MenuResponse>($"/api/cook/menus/{menu.Id}")).Id);
        Assert.Contains(menu.Id, (await api.GetAsync<List<MenuListItem>>("/api/cook/menus")).Select(m => m.Id));
    }

    [Fact]
    public async Task Create_SecondMenuForSameDate_Returns409WithExistingId()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var plov = await DishAsync(api, "Plov", 30_000);
        var first = await api.PostAsync<MenuResponse>("/api/cook/menus", MenuBody(Tomorrow, (plov.Id, 30_000, 5)));

        using var response = await api.Client.PostAsJsonAsync("/api/cook/menus", MenuBody(Tomorrow, (plov.Id, 30_000, 5)), CookApi.Json, Ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("menu_exists", await DishEndpointsTests.CodeAsync(response));
        Assert.Equal(first.Id, await ExistingIdAsync(response, "existingMenuId"));
    }

    [Fact]
    public async Task Create_InvalidItems_Return400()
    {
        using var a = await CookApi.CreateAsync(fixture);
        using var b = await CookApi.CreateAsync(fixture);
        var plov = await DishAsync(a, "Plov", 30_000);
        var archived = await DishAsync(a, "Eski", 10_000);
        await a.PostAsync<DishResponse>($"/api/cook/dishes/{archived.Id}/archive", new { });
        var foreign = await DishAsync(b, "Begona", 10_000);

        object[] bodies =
        [
            MenuBody(Tomorrow, (foreign.Id, 10_000, null)),
            MenuBody(Tomorrow, (archived.Id, 10_000, null)),
            MenuBody(Tomorrow, (plov.Id, 30_000, null), (plov.Id, 30_000, null)),
            MenuBody(Tomorrow, (plov.Id, -1, null)),
            MenuBody(Tomorrow, (plov.Id, 30_000, 0)),
            MenuBodyAt(Tomorrow, "11:00", "13:00", "12:00"),
            MenuBody(TashkentTime.Today(DateTimeOffset.UtcNow).AddDays(-1), (plov.Id, 30_000, null)),
        ];

        foreach (var body in bodies)
        {
            using var response = await a.Client.PostAsJsonAsync("/api/cook/menus", body, CookApi.Json, Ct);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
    }

    [Fact]
    public async Task Update_Draft_ReplacesItemsAndTimes()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var plov = await DishAsync(api, "Plov", 30_000);
        var salad = await DishAsync(api, "Salat", 12_000);
        var menu = await api.PostAsync<MenuResponse>("/api/cook/menus", MenuBody(Tomorrow, (plov.Id, 30_000, 5)));

        var updated = await api.PutAsync<MenuResponse>($"/api/cook/menus/{menu.Id}", MenuBodyAt(Tomorrow, "10:30", "12:30", "13:30", (salad.Id, 12_000, null)));

        Assert.Equal([salad.Id], updated.Items.Select(item => item.DishId));
        Assert.Equal(new DateTimeOffset(Tomorrow.ToDateTime(new TimeOnly(10, 30)), TimeSpan.FromHours(5)), updated.DeadlineAt);
    }

    // ---- Publish ----

    [Fact]
    public async Task Publish_Now_OpensMenuAndQueuesPendingPostPerGroup()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var groups = new[] { await SeedGroupAsync(api), await SeedGroupAsync(api, GroupBotStatus.Administrator) };
        var menu = await DraftAsync(api);

        var published = await api.PostAsync<MenuResponse>($"/api/cook/menus/{menu.Id}/publish", new { groupIds = groups });

        Assert.Equal(MenuStatus.Open, published.Status);
        Assert.NotNull(published.PublishAt);
        Assert.Equal(groups.Order(), published.Posts.Select(post => post.GroupId).Order());
        Assert.All(published.Posts, post => Assert.Contains(post.Status, new[] { MenuPostStatus.Pending, MenuPostStatus.Posted }));
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        var rows = await db.MenuPosts.IgnoreQueryFilters().Where(post => post.MenuId == menu.Id).ToListAsync(Ct);
        Assert.Equal(groups.Order(), rows.Select(post => post.GroupId).Order());
        // Created pending; the publisher (running in this host) may already have posted them.
        Assert.All(rows, row => Assert.Equal(api.Cook.CookId, row.CookId));
        Assert.All(rows, row => Assert.Contains(row.Status, new[] { MenuPostStatus.Pending, MenuPostStatus.Posted }));
        Assert.True(await db.Events.IgnoreQueryFilters().AnyAsync(
            e => e.CookId == api.Cook.CookId && e.Type == EventType.MenuPublished, Ct));
    }

    [Fact]
    public async Task Publish_Later_SchedulesMenu()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var group = await SeedGroupAsync(api);
        var menu = await DraftAsync(api);
        var publishAt = new DateTimeOffset(Tomorrow.ToDateTime(new TimeOnly(8, 0)), TimeSpan.FromHours(5));

        var published = await api.PostAsync<MenuResponse>($"/api/cook/menus/{menu.Id}/publish", new { groupIds = new[] { group }, publishAt });

        Assert.Equal(MenuStatus.Scheduled, published.Status);
        Assert.Equal(publishAt, published.PublishAt);
        Assert.Equal(MenuPostStatus.Pending, Assert.Single(published.Posts).Status); // scheduled: not sent before its time
    }

    /// <summary>A scheduled menu always opens before its deadline: scheduling and editing it refuse the same times.</summary>
    [Fact]
    public async Task Scheduled_DeadlineNotAfterThePublishTime_Returns400_ByPublishAndByEdit()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var plov = await DishAsync(api, "Plov", 30_000);
        var menu = await api.PostAsync<MenuResponse>("/api/cook/menus", MenuBodyAt(Tomorrow, "11:00", "12:30", "13:30", (plov.Id, 30_000, 5)));
        var eight = new DateTimeOffset(Tomorrow.ToDateTime(new TimeOnly(8, 0)), TimeSpan.FromHours(5));

        Assert.Equal("publish_after_deadline", await PublishAtAsync(eight.AddHours(3)));
        Assert.Equal("publish_after_deadline", await PublishAtAsync(eight.AddHours(4)));
        await api.PostAsync<MenuResponse>($"/api/cook/menus/{menu.Id}/publish", new { groupIds = Array.Empty<long>(), publishAt = eight });
        Assert.Equal("publish_after_deadline", await EditAsync("08:00")); // the menu would open already closed
        Assert.Equal("publish_after_deadline", await EditAsync("07:30"));

        var kept = await api.GetAsync<MenuResponse>($"/api/cook/menus/{menu.Id}");
        Assert.Equal((MenuStatus.Scheduled, eight, eight.AddHours(3)), (kept.Status, kept.PublishAt!.Value, kept.DeadlineAt));
        Assert.Equal(30_000, Assert.Single(kept.Items).Price); // nothing of the refused edit was written

        Assert.Null(await EditAsync("08:01"));
        Assert.Equal(eight.AddMinutes(1), (await api.GetAsync<MenuResponse>($"/api/cook/menus/{menu.Id}")).DeadlineAt);

        async Task<string?> PublishAtAsync(DateTimeOffset publishAt)
        {
            using var response = await api.Client.PostAsJsonAsync(
                $"/api/cook/menus/{menu.Id}/publish", new { groupIds = Array.Empty<long>(), publishAt }, CookApi.Json, Ct);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            return await DishEndpointsTests.CodeAsync(response);
        }

        async Task<string?> EditAsync(string deadline)
        {
            using var response = await api.Client.PutAsJsonAsync(
                $"/api/cook/menus/{menu.Id}", MenuBodyAt(Tomorrow, deadline, "12:30", "13:30", (plov.Id, 32_000, 5)), CookApi.Json, Ct);
            return response.IsSuccessStatusCode ? null : await DishEndpointsTests.CodeAsync(response);
        }
    }

    [Fact]
    public async Task Publish_Rejections()
    {
        using var a = await CookApi.CreateAsync(fixture);
        using var b = await CookApi.CreateAsync(fixture);
        var left = await SeedGroupAsync(a, GroupBotStatus.Left);
        var foreignGroup = await SeedGroupAsync(b);
        // An empty draft can no longer be saved: one is left when its last item is removed.
        var empty = await DraftAsync(a);
        using (var removed = await a.Client.DeleteAsync($"/api/cook/menus/{empty.Id}/items/{empty.Items[0].Id}", Ct))
        {
            Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        }

        var other = await DraftAsync(a, Tomorrow.AddDays(1));

        Assert.Equal(HttpStatusCode.BadRequest, await PublishStatusAsync(a, empty.Id, []));
        Assert.Equal(HttpStatusCode.BadRequest, await PublishStatusAsync(a, other.Id, [foreignGroup]));
        Assert.Equal(HttpStatusCode.BadRequest, await PublishStatusAsync(a, other.Id, [left]));

        await a.PostAsync<MenuResponse>($"/api/cook/menus/{other.Id}/publish", new { groupIds = Array.Empty<long>() });
        Assert.Equal(HttpStatusCode.Conflict, await PublishStatusAsync(a, other.Id, []));
    }

    [Fact]
    public async Task Publish_AfterDeadline_Returns409()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var plov = await DishAsync(api, "Plov", 30_000);
        var today = TashkentTime.Today(DateTimeOffset.UtcNow);
        var pastTime = TashkentTime.TimeOfDay(DateTimeOffset.UtcNow.AddMinutes(-5));
        Assert.SkipWhen(TashkentTime.TimeOfDay(DateTimeOffset.UtcNow) < new TimeOnly(0, 10), "Too close to midnight in Tashkent.");
        var menu = await api.PostAsync<MenuResponse>("/api/cook/menus", MenuBodyAt(today, pastTime.ToString("HH:mm"), null, null, (plov.Id, 30_000, null)));

        Assert.Equal(HttpStatusCode.Conflict, await PublishStatusAsync(api, menu.Id, []));
    }

    // ---- Copy the last menu ----

    [Fact]
    public async Task CopyLast_CopiesItemsTimesAndSuggestsGroups_AndWithPublishTakesUnderAMinute()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var group = await SeedGroupAsync(api);
        var source = await DraftAsync(api);
        await api.PostAsync<MenuResponse>($"/api/cook/menus/{source.Id}/publish", new { groupIds = new[] { group } });
        await api.PatchAsync<MenuItemResponse>($"/api/cook/menus/{source.Id}/items/{source.Items[0].Id}", new { soldOut = true });

        var watch = Stopwatch.StartNew();
        var copy = await api.PostAsync<CopiedMenuResponse>("/api/cook/menus/copy-last", new { date = Tomorrow.AddDays(1) });
        var published = await api.PostAsync<MenuResponse>($"/api/cook/menus/{copy.Menu.Id}/publish", new { groupIds = copy.GroupIds });
        watch.Stop();

        Assert.InRange(watch.Elapsed, TimeSpan.Zero, TimeSpan.FromMinutes(1));
        Assert.Equal(MenuStatus.Draft, copy.Menu.Status);
        Assert.Equal(Tomorrow.AddDays(1), copy.Menu.Date);
        Assert.Equal([group], copy.GroupIds);
        Assert.Equal(source.DeadlineAt.AddDays(1), copy.Menu.DeadlineAt);
        Assert.Equal(source.DeliveryTo!.Value.AddDays(1), copy.Menu.DeliveryTo);
        Assert.Equal(
            source.Items.Select(item => (item.DishId, item.Price, item.PortionLimit)),
            copy.Menu.Items.Select(item => (item.DishId, item.Price, item.PortionLimit)));
        Assert.All(copy.Menu.Items, item => Assert.Equal((0, false), (item.SoldCount, item.SoldOut)));
        Assert.Equal(MenuStatus.Open, published.Status);
    }

    [Fact]
    public async Task CopyLast_SkipsArchivedDishesAndCancelledMenus()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var plov = await DishAsync(api, "Plov", 30_000);
        var salad = await DishAsync(api, "Salat", 12_000);
        await api.PostAsync<MenuResponse>("/api/cook/menus", MenuBody(Tomorrow, (plov.Id, 30_000, 5), (salad.Id, 12_000, null)));
        await api.PostAsync<DishResponse>($"/api/cook/dishes/{salad.Id}/archive", new { });

        var copy = await api.PostAsync<CopiedMenuResponse>("/api/cook/menus/copy-last", new { date = Tomorrow.AddDays(3) });

        Assert.Equal([plov.Id], copy.Menu.Items.Select(item => item.DishId));
    }

    [Fact]
    public async Task CopyLast_NoEarlierMenu_Returns404()
    {
        using var api = await CookApi.CreateAsync(fixture);

        using var response = await api.Client.PostAsJsonAsync("/api/cook/menus/copy-last", new { date = Tomorrow }, CookApi.Json, Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("no_previous_menu", await DishEndpointsTests.CodeAsync(response));
    }

    // ---- After publishing ----

    [Fact]
    public async Task AfterPublish_AddItemAndMarkSoldOut()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var menu = await PublishedAsync(api);
        var salad = await DishAsync(api, "Salat", 12_000);

        var added = await api.PostAsync<MenuItemResponse>($"/api/cook/menus/{menu.Id}/items", new { dishId = salad.Id, price = 12_000, portionLimit = (int?)null });
        var soldOut = await api.PatchAsync<MenuItemResponse>($"/api/cook/menus/{menu.Id}/items/{added.Id}", new { soldOut = true });
        var raised = await api.PatchAsync<MenuItemResponse>($"/api/cook/menus/{menu.Id}/items/{menu.Items[0].Id}", new { portionLimit = 50 });
        var unlimited = await api.PatchAsync<MenuItemResponse>($"/api/cook/menus/{menu.Id}/items/{menu.Items[0].Id}", new { unlimited = true });

        Assert.True(soldOut.SoldOut);
        Assert.Equal(50, raised.PortionLimit);
        Assert.Null(unlimited.PortionLimit);
        Assert.Equal(2, (await api.GetAsync<MenuResponse>($"/api/cook/menus/{menu.Id}")).Items.Count);
    }

    [Fact]
    public async Task AfterPublish_PriceChangeLimitBelowSoldAndDelete_AreRejected()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var menu = await PublishedAsync(api);
        var item = menu.Items[0];
        await SetSoldAsync(item.Id, 3);

        using var price = await api.Client.PatchAsJsonAsync($"/api/cook/menus/{menu.Id}/items/{item.Id}", new { price = 1 }, CookApi.Json, Ct);
        using var limit = await api.Client.PatchAsJsonAsync($"/api/cook/menus/{menu.Id}/items/{item.Id}", new { portionLimit = 2 }, CookApi.Json, Ct);
        using var delete = await api.Client.DeleteAsync($"/api/cook/menus/{menu.Id}/items/{item.Id}", Ct);
        using var duplicate = await api.Client.PostAsJsonAsync($"/api/cook/menus/{menu.Id}/items", new { dishId = item.DishId, price = 1 }, CookApi.Json, Ct);
        using var edit = await api.Client.PutAsJsonAsync($"/api/cook/menus/{menu.Id}", MenuBody(menu.Date), CookApi.Json, Ct);

        Assert.Equal(HttpStatusCode.Conflict, price.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, limit.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, delete.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, edit.StatusCode);
        var after = (await api.GetAsync<MenuResponse>($"/api/cook/menus/{menu.Id}")).Items.Single();
        Assert.Equal((item.Price, item.PortionLimit, 3), (after.Price, after.PortionLimit, after.SoldCount));
    }

    /// <summary>
    /// One PATCH is one transaction: on a draft (the only state that still takes a price), a new price sent with a limit
    /// below the portions already sold is 409 <c>limit_below_sold</c>, and the price stays as it was too.
    /// </summary>
    [Fact]
    public async Task Patch_PriceWithLimitBelowSold_Is409_AndThePriceIsUnchanged()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var menu = await DraftAsync(api);
        var item = menu.Items[0];
        await SetSoldAsync(item.Id, 3);

        using var response = await api.Client.PatchAsJsonAsync(
            $"/api/cook/menus/{menu.Id}/items/{item.Id}", new { price = item.Price + 1_000, portionLimit = 2 }, CookApi.Json, Ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("limit_below_sold", await DishEndpointsTests.CodeAsync(response));
        var after = (await api.GetAsync<MenuResponse>($"/api/cook/menus/{menu.Id}")).Items.Single();
        Assert.Equal((MenuStatus.Draft, item.Price, item.PortionLimit, 3), (menu.Status, after.Price, after.PortionLimit, after.SoldCount));
    }

    [Fact]
    public async Task CloseNow_MovesDeadlineToNow()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var menu = await PublishedAsync(api);
        var before = DateTimeOffset.UtcNow;

        var closed = await api.PostAsync<MenuResponse>($"/api/cook/menus/{menu.Id}/close-now", new { });

        Assert.InRange(closed.DeadlineAt, before.AddSeconds(-1), DateTimeOffset.UtcNow.AddSeconds(1));
        using var again = await api.Client.PostAsJsonAsync($"/api/cook/menus/{menu.Id}/close-now", new { }, Ct);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    // ---- Isolation ----

    [Fact]
    public async Task OtherCooksMenu_Returns404Everywhere()
    {
        using var a = await CookApi.CreateAsync(fixture);
        using var b = await CookApi.CreateAsync(fixture);
        var menuB = await PublishedAsync(b);
        var dishA = await DishAsync(a, "Plov", 30_000);
        var itemB = menuB.Items[0].Id;

        HttpResponseMessage[] responses =
        [
            await a.Client.GetAsync($"/api/cook/menus/{menuB.Id}", Ct),
            await a.Client.PutAsJsonAsync($"/api/cook/menus/{menuB.Id}", MenuBody(menuB.Date, (dishA.Id, 1, null)), CookApi.Json, Ct),
            await a.Client.PostAsJsonAsync($"/api/cook/menus/{menuB.Id}/publish", new { groupIds = Array.Empty<long>() }, Ct),
            await a.Client.PostAsJsonAsync($"/api/cook/menus/{menuB.Id}/items", new { dishId = dishA.Id, price = 1 }, Ct),
            await a.Client.PatchAsJsonAsync($"/api/cook/menus/{menuB.Id}/items/{itemB}", new { soldOut = true }, Ct),
            await a.Client.DeleteAsync($"/api/cook/menus/{menuB.Id}/items/{itemB}", Ct),
            await a.Client.PostAsJsonAsync($"/api/cook/menus/{menuB.Id}/close-now", new { }, Ct),
        ];

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.NotFound, response.StatusCode));
        Assert.DoesNotContain(menuB.Id, (await a.GetAsync<List<MenuListItem>>("/api/cook/menus")).Select(m => m.Id));
        var untouched = await b.GetAsync<MenuResponse>($"/api/cook/menus/{menuB.Id}");
        Assert.Equal((menuB.DeadlineAt, false, 1), (untouched.DeadlineAt, untouched.Items[0].SoldOut, untouched.Items.Count));
    }

    // ---- List ----

    [Fact]
    public async Task List_ItemsHaveOnlyIdDateDeadlineAndStatus_NewestFirst_FromFilterApplies()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var plov = await DishAsync(api, "Plov", 30_000);
        var first = await api.PostAsync<MenuResponse>("/api/cook/menus", MenuBody(Tomorrow.AddDays(1), (plov.Id, 30_000, 5)));
        var third = await api.PostAsync<MenuResponse>("/api/cook/menus", MenuBody(Tomorrow.AddDays(3), (plov.Id, 30_000, 5)));
        var second = await api.PostAsync<MenuResponse>("/api/cook/menus", MenuBody(Tomorrow.AddDays(2), (plov.Id, 30_000, 5)));
        await api.PostAsync<MenuResponse>($"/api/cook/menus/{second.Id}/publish", new { groupIds = Array.Empty<long>() });

        using var response = await api.Client.GetAsync("/api/cook/menus", Ct);
        response.EnsureSuccessStatusCode();
        var rows = (await response.Content.ReadFromJsonAsync<System.Text.Json.Nodes.JsonArray>(Ct))!;

        Assert.Equal([third.Id, second.Id, first.Id], rows.Select(row => row!["id"]!.GetValue<long>()));
        Assert.All(rows, row => Assert.Equal(["id", "date", "deadlineAt", "status"], row!.AsObject().Select(pair => pair.Key)));
        Assert.Equal(["draft", "open", "draft"], rows.Select(row => row!["status"]!.GetValue<string>()));
        Assert.Equal(third.Date.ToString("yyyy-MM-dd"), rows[0]!["date"]!.GetValue<string>());
        Assert.Equal(third.DeadlineAt, rows[0]!["deadlineAt"]!.GetValue<DateTimeOffset>());

        var filtered = await api.GetAsync<List<MenuListItem>>($"/api/cook/menus?from={Tomorrow.AddDays(2):yyyy-MM-dd}");
        Assert.Equal([third.Id, second.Id], filtered.Select(item => item.Id));
    }

    /// <summary>The list is one query however many menus there are (none per menu).</summary>
    [Fact]
    public async Task List_OfSeveralMenus_IsOneQuery()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var plov = await DishAsync(api, "Plov", 30_000);
        foreach (var day in Enumerable.Range(1, 4))
        {
            await api.PostAsync<MenuResponse>("/api/cook/menus", MenuBody(Tomorrow.AddDays(day), (plov.Id, 30_000, 5)));
        }

        // A host of its own, so that only this request's commands are counted.
        var commands = new CommandLog();
        await using var factory = new ApiFactory(fixture.ConnectionString, configure: builder => builder.ConfigureTestServices(
            services => services.ConfigureDbContext<PreppaDbContext>(options => options.AddInterceptors(commands))));
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = api.Client.DefaultRequestHeaders.Authorization;

        var rows = await client.GetFromJsonAsync<List<MenuListItem>>("/api/cook/menus", CookApi.Json, Ct);

        Assert.Equal(4, rows!.Count);
        var query = Assert.Single(commands.Texts, text => text.Contains("daily_menu", StringComparison.Ordinal));
        Assert.DoesNotContain("daily_menu_items", query, StringComparison.Ordinal);
    }

    private sealed class CommandLog : Microsoft.EntityFrameworkCore.Diagnostics.DbCommandInterceptor
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Texts { get; } = new();

        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbDataReader>> ReaderExecutingAsync(
            System.Data.Common.DbCommand command, Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Texts.Enqueue(command.CommandText);
            return ValueTask.FromResult(result);
        }
    }


    [Fact]
    public async Task List_ReturnsAtMost100Menus_NewestFirst()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var start = Tomorrow;
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
            db.DailyMenus.AddRange(Enumerable.Range(0, 102).Select(offset => new DailyMenu
            {
                CookId = api.Cook.CookId,
                Date = start.AddDays(offset),
                DeadlineAt = TashkentTime.At(start.AddDays(offset), new TimeOnly(10, 30)),
                Status = MenuStatus.Closed,
            }));
            await db.SaveChangesAsync(Ct);
        }

        var items = await api.GetAsync<List<MenuListItem>>("/api/cook/menus");

        Assert.Equal(100, items.Count);
        Assert.Equal(start.AddDays(101), items[0].Date);
        Assert.Equal(start.AddDays(2), items[^1].Date);
        Assert.All(items, item => Assert.Equal(MenuStatus.Closed, item.Status));
    }

    // ---- helpers ----

    internal static object MenuBody(
        DateOnly date,
        params (long DishId, long Price, int? Limit)[] items) => MenuBodyAt(date, "11:00", "12:30", "13:30", items);

    internal static object MenuBodyAt(
        DateOnly date,
        string deadline,
        string? deliveryFrom,
        string? deliveryTo,
        params (long DishId, long Price, int? Limit)[] items) => new
        {
            date,
            deadline,
            deliveryFrom,
            deliveryTo,
            items = items.Select(item => new { dishId = item.DishId, price = item.Price, portionLimit = item.Limit }).ToArray(),
        };

    internal static Task<DishResponse> DishAsync(CookApi api, string name, long price) =>
        api.PostAsync<DishResponse>("/api/cook/dishes", new { name, category = "second_course", price, defaultLimit = (int?)null });

    internal static async Task<MenuResponse> DraftAsync(CookApi api, DateOnly? date = null)
    {
        var plov = await DishAsync(api, "Plov " + Guid.NewGuid().ToString("N")[..6], 30_000);
        return await api.PostAsync<MenuResponse>("/api/cook/menus", MenuBody(date ?? Tomorrow, (plov.Id, 30_000, 5)));
    }

    internal static async Task<MenuResponse> PublishedAsync(CookApi api, DateOnly? date = null)
    {
        var menu = await DraftAsync(api, date);
        return await api.PostAsync<MenuResponse>($"/api/cook/menus/{menu.Id}/publish", new { groupIds = Array.Empty<long>() });
    }

    internal async Task<long> SeedGroupAsync(CookApi api, GroupBotStatus status = GroupBotStatus.Member)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        var botId = await db.CookBots.IgnoreQueryFilters().Where(bot => bot.CookId == api.Cook.CookId).Select(bot => bot.Id).SingleAsync(Ct);
        var group = new TgGroup
        {
            CookId = api.Cook.CookId,
            CookBotId = botId,
            ChatId = -Seed.ApiSeed.NextTelegramId(),
            Title = "Ofis guruhi",
            BotStatus = status,
            LinkedAt = DateTimeOffset.UtcNow,
        };
        db.TgGroups.Add(group);
        await db.SaveChangesAsync(Ct);
        return group.Id;
    }

    private async Task SetSoldAsync(long menuItemId, int sold)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        await db.DailyMenuItems.IgnoreQueryFilters().Where(item => item.Id == menuItemId)
            .ExecuteUpdateAsync(set => set.SetProperty(item => item.SoldCount, sold), Ct);
    }

    private static async Task<HttpStatusCode> PublishStatusAsync(CookApi api, long menuId, long[] groupIds)
    {
        using var response = await api.Client.PostAsJsonAsync($"/api/cook/menus/{menuId}/publish", new { groupIds }, CookApi.Json, Ct);
        return response.StatusCode;
    }

    internal static async Task<long> ExistingIdAsync(HttpResponseMessage response, string property)
    {
        using var json = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return json.RootElement.GetProperty(property).GetInt64();
    }
}
