using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Oshpazim.Api.Cooks;
using Oshpazim.Domain;
using Oshpazim.Domain.Menus;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Tests.Cooks;

/// <summary>
/// Writes to a menu's items (add, change, delete, the draft's PUT) take the menu row FOR UPDATE first and read its status after the
/// lock (SPEC "Qurish tartibi" 15, B2): a publish or a close that holds the menu runs wholly before them, and a lock
/// held longer than 5 s is 409 <c>menu_busy</c>, never a 500.
/// </summary>
public sealed class MenuItemLockTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => CookApi.Ct;

    private static DateOnly Tomorrow => TashkentTime.Today(DateTimeOffset.UtcNow).AddDays(1);

    /// <summary>
    /// A publish holds the menu FOR UPDATE and opens it: a price change sent meanwhile waits for it and then sees the
    /// open menu, so the price stays.
    /// </summary>
    [Fact]
    public async Task PriceChange_DuringPublish_WaitsThenIsPriceLocked()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var menu = await MenuEndpointsTests.DraftAsync(api);
        var item = menu.Items[0];
        await using var publish = await HeldMenuLock.TakeAsync(fixture.ConnectionString, menu.Id, "open");

        var patch = api.Client.PatchAsJsonAsync(
            $"/api/cook/menus/{menu.Id}/items/{item.Id}", new { price = item.Price + 1_000 }, CookApi.Json, Ct);
        await publish.WaitUntilBlockingAsync(patch);
        await publish.CommitAsync();
        using var response = await patch;

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("price_locked", await DishEndpointsTests.CodeAsync(response));
        Assert.Equal(item.Price, await PriceAsync(item.Id));
    }

    /// <summary>A delete sent during a publish waits for it and then sees the open menu: the dish stays.</summary>
    [Fact]
    public async Task DeleteItem_DuringPublish_WaitsThenIsRefused()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var menu = await MenuEndpointsTests.DraftAsync(api);
        var item = menu.Items[0];
        await using var publish = await HeldMenuLock.TakeAsync(fixture.ConnectionString, menu.Id, "open");

        var delete = api.Client.DeleteAsync($"/api/cook/menus/{menu.Id}/items/{item.Id}", Ct);
        await publish.WaitUntilBlockingAsync(delete);
        await publish.CommitAsync();
        using var response = await delete;

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("menu_published", await DishEndpointsTests.CodeAsync(response));
        Assert.Equal(1, await ItemCountAsync(menu.Id));
    }

    /// <summary>
    /// A menu edit (PUT replaces the items of a draft) sent during a publish waits for it and then sees the open menu:
    /// the items stay as published.
    /// </summary>
    [Fact]
    public async Task UpdateMenu_DuringPublish_WaitsThenIsRefused()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var menu = await MenuEndpointsTests.DraftAsync(api);
        var salad = await MenuEndpointsTests.DishAsync(api, "Salat", 12_000);
        await using var publish = await HeldMenuLock.TakeAsync(fixture.ConnectionString, menu.Id, "open");

        var put = api.Client.PutAsJsonAsync(
            $"/api/cook/menus/{menu.Id}", MenuEndpointsTests.MenuBody(menu.Date, (salad.Id, 12_000, null)), CookApi.Json, Ct);
        await publish.WaitUntilBlockingAsync(put);
        await publish.CommitAsync();
        using var response = await put;

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("menu_published", await DishEndpointsTests.CodeAsync(response));
        Assert.Equal(menu.Items.Select(item => (item.Id, item.DishId, item.Price)), await ItemsAsync(menu.Id));
    }

    /// <summary>A dish added while the menu is being closed waits for the close and then sees it closed.</summary>
    [Fact]
    public async Task AddItem_DuringClose_WaitsThenIsRefused()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var menu = await MenuEndpointsTests.PublishedAsync(api);
        var salad = await MenuEndpointsTests.DishAsync(api, "Salat", 12_000);
        await using var close = await HeldMenuLock.TakeAsync(fixture.ConnectionString, menu.Id, "closed");

        var add = api.Client.PostAsJsonAsync(
            $"/api/cook/menus/{menu.Id}/items", new { dishId = salad.Id, price = 12_000 }, CookApi.Json, Ct);
        await close.WaitUntilBlockingAsync(add);
        await close.CommitAsync();
        using var response = await add;

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("menu_closed", await DishEndpointsTests.CodeAsync(response));
        Assert.Equal(1, await ItemCountAsync(menu.Id));
    }

    /// <summary>
    /// A menu lock held longer than <c>lock_timeout</c> (5 s): every item write gives up with 409 <c>menu_busy</c>
    /// (a text the Mini App shows), not a 500, and changes nothing. The four run at once on four menus.
    /// </summary>
    [Fact]
    public async Task ItemWrites_MenuLockedLongerThanTimeout_Return409MenuBusy()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var patched = await MenuEndpointsTests.DraftAsync(api, Tomorrow);
        var deleted = await MenuEndpointsTests.DraftAsync(api, Tomorrow.AddDays(1));
        var added = await MenuEndpointsTests.DraftAsync(api, Tomorrow.AddDays(2));
        var replaced = await MenuEndpointsTests.DraftAsync(api, Tomorrow.AddDays(3));
        var salad = await MenuEndpointsTests.DishAsync(api, "Salat", 12_000);
        await using var patchedLock = await HeldMenuLock.TakeAsync(fixture.ConnectionString, patched.Id, newStatus: null);
        await using var deletedLock = await HeldMenuLock.TakeAsync(fixture.ConnectionString, deleted.Id, newStatus: null);
        await using var addedLock = await HeldMenuLock.TakeAsync(fixture.ConnectionString, added.Id, newStatus: null);
        await using var replacedLock = await HeldMenuLock.TakeAsync(fixture.ConnectionString, replaced.Id, newStatus: null);
        var item = patched.Items[0];

        var stopwatch = Stopwatch.StartNew();
        var responses = await Task.WhenAll(
            api.Client.PatchAsJsonAsync(
                $"/api/cook/menus/{patched.Id}/items/{item.Id}", new { price = item.Price + 1_000 }, CookApi.Json, Ct),
            api.Client.DeleteAsync($"/api/cook/menus/{deleted.Id}/items/{deleted.Items[0].Id}", Ct),
            api.Client.PostAsJsonAsync(
                $"/api/cook/menus/{added.Id}/items", new { dishId = salad.Id, price = 12_000 }, CookApi.Json, Ct),
            api.Client.PutAsJsonAsync(
                $"/api/cook/menus/{replaced.Id}", MenuEndpointsTests.MenuBody(replaced.Date, (salad.Id, 12_000, null)), CookApi.Json, Ct));
        stopwatch.Stop();

        foreach (var response in responses)
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal("menu_busy", await DishEndpointsTests.CodeAsync(response));
            response.Dispose();
        }

        Assert.True(stopwatch.Elapsed >= TimeSpan.FromSeconds(4.5), $"Gave up after {stopwatch.Elapsed}, before the 5 s lock_timeout.");
        Assert.Equal(item.Price, await PriceAsync(item.Id));
        Assert.Equal(1, await ItemCountAsync(deleted.Id));
        Assert.Equal(1, await ItemCountAsync(added.Id));
        Assert.Equal(replaced.Items.Select(row => (row.Id, row.DishId, row.Price)), await ItemsAsync(replaced.Id));
    }

    /// <summary>
    /// 20 rounds of a publish and a price change sent together on a fresh draft (SPEC B2, owner's decision 7b). Only
    /// invariants: no 500 (a deadlock would be one), the publish always opens the menu, and the price in the database
    /// is what the price change's answer says happened (200: the new price; 409 <c>price_locked</c>: the old one).
    /// </summary>
    [Fact]
    public async Task PublishAndPriceChange_InParallel_StayConsistent()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var (changedFirst, publishedFirst) = (0, 0);
        for (var round = 0; round < 20; round++)
        {
            var menu = await MenuEndpointsTests.DraftAsync(api, Tomorrow.AddDays(round));
            var item = menu.Items[0];
            var newPrice = item.Price + 1_000 + round;
            var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Task<HttpResponseMessage> Publish() => Task.Run(
                async () =>
                {
                    await start.Task;
                    return await api.Client.PostAsJsonAsync(
                        $"/api/cook/menus/{menu.Id}/publish", new { groupIds = Array.Empty<long>() }, CookApi.Json, Ct);
                },
                Ct);
            Task<HttpResponseMessage> Patch() => Task.Run(
                async () =>
                {
                    await start.Task;
                    return await api.Client.PatchAsJsonAsync(
                        $"/api/cook/menus/{menu.Id}/items/{item.Id}", new { price = newPrice }, CookApi.Json, Ct);
                },
                Ct);

            // Alternate which request is queued first, so both orders get their chance.
            Task<HttpResponseMessage> publishTask, patchTask;
            if (round % 2 == 0)
            {
                publishTask = Publish();
                patchTask = Patch();
            }
            else
            {
                patchTask = Patch();
                publishTask = Publish();
            }

            start.SetResult();
            using var publish = await publishTask;
            using var patch = await patchTask;

            Assert.Equal(HttpStatusCode.OK, publish.StatusCode);
            var price = await PriceAsync(item.Id);
            if (patch.StatusCode == HttpStatusCode.OK)
            {
                changedFirst++;
                var answered = await patch.Content.ReadFromJsonAsync<MenuItemResponse>(CookApi.Json, Ct);
                Assert.Equal((newPrice, newPrice), (answered!.Price, price));
            }
            else
            {
                publishedFirst++;
                Assert.Equal(HttpStatusCode.Conflict, patch.StatusCode);
                Assert.Equal("price_locked", await DishEndpointsTests.CodeAsync(patch));
                Assert.Equal(item.Price, price);
            }

            Assert.Equal(MenuStatus.Open, (await api.GetAsync<MenuResponse>($"/api/cook/menus/{menu.Id}")).Status);
        }

        TestContext.Current.TestOutputHelper?.WriteLine(
            $"Price changed before the publish {changedFirst}×, refused after it (price_locked) {publishedFirst}×");
    }

    /// <summary>
    /// Criterion 6, last sentence: the publish transaction makes no call to Telegram (else it would hold the menu FOR
    /// UPDATE across a round trip and every item write meanwhile would be <c>menu_busy</c>). This cook's own bot holds
    /// every send; the publish still answers, and while the publisher's send waits, another connection already sees the
    /// open menu and its pending post committed.
    /// </summary>
    [Fact]
    public async Task Publish_CommitsBeforeAnyTelegramCall()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var group = await new MenuEndpointsTests(fixture).SeedGroupAsync(api);
        var menu = await MenuEndpointsTests.DraftAsync(api);
        var telegram = fixture.Factory.Telegram;
        var botId = api.Cook.BotId;

        // Only this test's bot: the shared host's workers serve every other test's bots.
        var heldText = telegram.Hold(botId, "sendMessage", _ => true);
        var heldPhoto = telegram.Hold(botId, "sendPhoto", _ => true);
        try
        {
            using var publish = await api.Client
                .PostAsJsonAsync($"/api/cook/menus/{menu.Id}/publish", new { groupIds = new[] { group } }, CookApi.Json, Ct)
                .WaitAsync(TimeSpan.FromSeconds(10), Ct);
            Assert.Equal(HttpStatusCode.OK, publish.StatusCode);

            // The publisher found the committed post and is now inside the held send.
            await telegram.WaitForAsync(call => call.BotId == botId && call.Method is "sendMessage" or "sendPhoto");

            await using var connection = new NpgsqlConnection(fixture.ConnectionString);
            await connection.OpenAsync(Ct);
            await using var menuStatus = new NpgsqlCommand("SELECT status FROM daily_menus WHERE id = @id", connection);
            menuStatus.Parameters.AddWithValue("id", menu.Id);
            Assert.Equal("open", (string?)await menuStatus.ExecuteScalarAsync(Ct));
            await using var postStatus = new NpgsqlCommand(
                "SELECT status FROM menu_posts WHERE menu_id = @id AND group_id = @group", connection);
            postStatus.Parameters.AddWithValue("id", menu.Id);
            postStatus.Parameters.AddWithValue("group", group);
            Assert.Equal("pending", (string?)await postStatus.ExecuteScalarAsync(Ct));
        }
        finally
        {
            heldText.TrySetResult(null);
            heldPhoto.TrySetResult(null);
        }
    }

    private async Task<long> PriceAsync(long itemId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        return await db.DailyMenuItems.IgnoreQueryFilters().Where(item => item.Id == itemId).Select(item => item.Price).SingleAsync(Ct);
    }

    private async Task<List<(long Id, long? DishId, long Price)>> ItemsAsync(long menuId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        var items = await db.DailyMenuItems.IgnoreQueryFilters().Where(item => item.MenuId == menuId).OrderBy(item => item.Id)
            .Select(item => new { item.Id, item.DishId, item.Price }).ToListAsync(Ct);
        return items.Select(item => (item.Id, item.DishId, item.Price)).ToList();
    }

    private async Task<int> ItemCountAsync(long menuId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        return await db.DailyMenuItems.IgnoreQueryFilters().CountAsync(item => item.MenuId == menuId, Ct);
    }

    /// <summary>
    /// The menu row held FOR UPDATE in a connection and transaction of its own, as a publish (cook FOR SHARE, menu FOR
    /// UPDATE, status open) or the deadline close holds it. Disposing rolls back what was not committed.
    /// </summary>
    private sealed class HeldMenuLock : IAsyncDisposable
    {
        private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(10);

        private readonly string _connectionString;
        private readonly NpgsqlConnection _connection;
        private readonly NpgsqlTransaction _transaction;
        private readonly int _pid;

        private HeldMenuLock(string connectionString, NpgsqlConnection connection, NpgsqlTransaction transaction, int pid)
        {
            _connectionString = connectionString;
            _connection = connection;
            _transaction = transaction;
            _pid = pid;
        }

        /// <param name="newStatus">The status the holder writes under the lock (as the publish or close would), or null.</param>
        public static async Task<HeldMenuLock> TakeAsync(string connectionString, long menuId, string? newStatus)
        {
            var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(Ct);
            var transaction = await connection.BeginTransactionAsync(Ct);
            await using (var pid = new NpgsqlCommand("SELECT pg_backend_pid()", connection, transaction))
            await using (var lockMenu = new NpgsqlCommand("SELECT 1 FROM daily_menus WHERE id = @id FOR UPDATE", connection, transaction))
            {
                lockMenu.Parameters.AddWithValue("id", menuId);
                Assert.Equal(1, (int)(await lockMenu.ExecuteScalarAsync(Ct))!);
                var held = new HeldMenuLock(connectionString, connection, transaction, (int)(await pid.ExecuteScalarAsync(Ct))!);
                if (newStatus is not null)
                {
                    await using var update = new NpgsqlCommand(
                        "UPDATE daily_menus SET status = @status, publish_at = COALESCE(publish_at, now()) WHERE id = @id", connection, transaction);
                    update.Parameters.AddWithValue("status", newStatus);
                    update.Parameters.AddWithValue("id", menuId);
                    Assert.Equal(1, await update.ExecuteNonQueryAsync(Ct));
                }

                return held;
            }
        }

        /// <summary>
        /// Returns once another session waits for this transaction's locks (polled from a separate connection, bounded).
        /// Fails when <paramref name="request"/> answers first: it did not wait for the menu.
        /// </summary>
        public async Task WaitUntilBlockingAsync(Task<HttpResponseMessage> request)
        {
            await using var probe = new NpgsqlConnection(_connectionString);
            await probe.OpenAsync(Ct);
            var waited = Stopwatch.StartNew();
            while (waited.Elapsed < WaitLimit)
            {
                if (request.IsCompleted)
                {
                    using var response = await request;
                    Assert.Fail($"The request did not wait for the menu lock: it answered {(int)response.StatusCode} " +
                        $"{await response.Content.ReadAsStringAsync(Ct)}");
                }

                await using var blocked = new NpgsqlCommand(
                    "SELECT count(*) FROM pg_stat_activity WHERE @pid = ANY(pg_blocking_pids(pid))", probe);
                blocked.Parameters.AddWithValue("pid", _pid);
                if ((long)(await blocked.ExecuteScalarAsync(Ct))! > 0)
                {
                    return;
                }

                await Task.Delay(TimeSpan.FromMilliseconds(20), Ct);
            }

            Assert.Fail($"No request waited for the menu lock within {WaitLimit.TotalSeconds} s.");
        }

        public Task CommitAsync() => _transaction.CommitAsync(Ct);

        public async ValueTask DisposeAsync()
        {
            await _transaction.DisposeAsync();
            await _connection.DisposeAsync();
        }
    }
}
