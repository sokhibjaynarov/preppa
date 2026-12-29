using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Auth;
using Preppa.Api.Customers;
using Preppa.Api.Deadlines;
using Preppa.Api.Store;
using Preppa.Api.Tests.Customers;
using Preppa.Api.Tests.Seed;
using Preppa.Api.Tests.Telegram;
using Preppa.Domain;
using Preppa.Domain.Cooks;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;
using Preppa.Infrastructure.Persistence;
using static Preppa.Api.Tests.Telegram.TelegramUpdates;

namespace Preppa.Api.Tests.Store;

/// <summary>
/// The cart of a cook's site on its way to Telegram (docs/superpowers/specs/2026-12-29-cook-site.md, criteria 11, 12, 13, 17,
/// 18, 25 and 27).
/// </summary>
public sealed class StoreCartTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IServiceProvider Services => fixture.Services;

    /// <summary>Criterion 11: one row per visitor's cart, and its link stays the same whatever changes in it.</summary>
    [Fact]
    public async Task ACart_IsSavedOnce_AndItsLinkStays()
    {
        var (world, slug) = await OpenAsync();
        using var visitor = fixture.CreateClient();
        var cart = Guid.NewGuid();

        var first = await SaveAsync(visitor, slug, Body(world.MenuId, cart, (world.PlovItemId, 2)));
        var changed = await SaveAsync(visitor, slug, Body(world.MenuId, cart, (world.PlovItemId, 1), (world.SaladItemId, 3)));
        var another = await SaveAsync(visitor, slug, Body(world.MenuId, Guid.NewGuid(), (world.PlovItemId, 2)));

        Assert.Matches($"^https://t\\.me/cook_{world.Cook.BotId}_bot\\?start=w_[A-Za-z0-9_-]{{22}}$", first);
        Assert.Equal(first, changed);
        Assert.NotEqual(first, another);
        var rows = await RowsAsync(world);
        Assert.Equal(2, rows.Count);
        var row = rows.Single(saved => saved.ClientRequestId == cart);
        Assert.Equal([new WebCartLine(world.PlovItemId, 1), new WebCartLine(world.SaladItemId, 3)], WebCart.Read(row.Lines));
        Assert.InRange(row.ExpiresAt - DateTimeOffset.UtcNow, TimeSpan.FromHours(23), TimeSpan.FromHours(24));
    }

    [Fact]
    public async Task ABotWithAMainMiniApp_IsOpenedAtOnce()
    {
        var (world, slug) = await OpenAsync();
        await StoreApi.WriteAsync(Services, db => db.CookBots.IgnoreQueryFilters().Where(bot => bot.CookId == world.Cook.CookId)
            .ExecuteUpdateAsync(set => set.SetProperty(bot => bot.HasMainWebApp, true), Ct));
        using var visitor = fixture.CreateClient();

        Assert.Contains("_bot?startapp=w_", await SaveAsync(visitor, slug, Body(world.MenuId, Guid.NewGuid(), (world.PlovItemId, 1))), StringComparison.Ordinal);
    }

    /// <summary>A phone on a bad line sends the same cart several times at once.</summary>
    [Fact]
    public async Task TheSameCartAtOnce_IsOneRow()
    {
        var (world, slug) = await OpenAsync();
        using var visitor = fixture.CreateClient();
        var cart = Guid.NewGuid();

        var links = await Task.WhenAll(Enumerable.Range(1, 8).Select(qty => SaveAsync(visitor, slug, Body(world.MenuId, cart, (world.PlovItemId, qty)))));

        Assert.Single(links.Distinct());
        Assert.Single(await RowsAsync(world));
    }

    [Fact]
    public async Task ACartThatCannotBe_IsRefused()
    {
        var (world, slug) = await OpenAsync();
        var (other, _) = await OpenAsync();
        using var visitor = fixture.CreateClient();
        var id = Guid.NewGuid();

        object[] invalid =
        [
            Body(world.MenuId, id),
            Body(world.MenuId, id, (world.PlovItemId, 0)),
            Body(world.MenuId, id, (world.PlovItemId, 100)),
            Body(world.MenuId, id, (world.PlovItemId, 1), (world.PlovItemId, 2)),
            Body(world.MenuId, id, [.. Enumerable.Range(1, 51).Select(item => ((long)item, 1))]),
            Body(world.MenuId, Guid.Empty, (world.PlovItemId, 1)),
            new { menuId = world.MenuId, clientRequestId = id },
        ];
        foreach (var body in invalid)
        {
            using var response = await PostAsync(visitor, slug, "/carts", body);
            await CustomerApi.AssertProblemAsync(response, HttpStatusCode.BadRequest, "invalid_request");
        }

        using var foreign = await PostAsync(visitor, slug, "/carts", Body(other.MenuId, id, (other.PlovItemId, 1)));
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Empty(await RowsAsync(world));
        Assert.Empty(await RowsAsync(other));
    }

    [Fact]
    public async Task AClosedDay_AndACookWithoutABot_TakeNoCart()
    {
        var closed = await CustomerApi.SeedWorldAsync(Services, deadline: DateTimeOffset.UtcNow.AddMinutes(-1));
        var closedSlug = await StoreApi.OpenAsync(Services, closed.Cook.CookId);
        var (botless, botlessSlug) = await OpenAsync();
        await StoreApi.WriteAsync(Services, db => db.CookBots.IgnoreQueryFilters().Where(bot => bot.CookId == botless.Cook.CookId)
            .ExecuteUpdateAsync(set => set.SetProperty(bot => bot.Status, CookBotStatus.Disabled), Ct));
        using var visitor = fixture.CreateClient();

        using var late = await PostAsync(visitor, closedSlug, "/carts", Body(closed.MenuId, Guid.NewGuid(), (closed.PlovItemId, 1)));
        using var nowhere = await PostAsync(visitor, botlessSlug, "/carts", Body(botless.MenuId, Guid.NewGuid(), (botless.PlovItemId, 1)));

        await CustomerApi.AssertProblemAsync(late, HttpStatusCode.Conflict, "menu_not_open");
        await CustomerApi.AssertProblemAsync(nowhere, HttpStatusCode.Conflict, "menu_not_open");
    }

    /// <summary>Criterion 12: the bot answers a cart's link with a button that opens the Mini App with it.</summary>
    [Fact]
    public async Task Start_WithACart_GivesItsButton()
    {
        var (world, slug) = await OpenAsync();
        using var visitor = fixture.CreateClient();
        var token = TokenOf(await SaveAsync(visitor, slug, Body(world.MenuId, Guid.NewGuid(), (world.PlovItemId, 2))));

        var (text, url) = await StartAsync(world.Cook, User(ApiSeed.NextTelegramId()), "w_" + token);

        Assert.Equal($"Cook {world.Cook.BotId}: savatingiz tayyor. Buyurtmani yakunlash uchun tugmani bosing.", text);
        Assert.Equal($"{ApiFactory.MiniAppUrl}?b={world.Cook.BotId}&w={token}", url);
    }

    /// <summary>Criterion 12: a link that opens no cart is an ordinary start; the cook's own is the cook's.</summary>
    [Fact]
    public async Task Start_WithoutALiveCartOfThisCook_IsAnOrdinaryStart()
    {
        var (world, slug) = await OpenAsync();
        var (other, otherSlug) = await OpenAsync();
        using var visitor = fixture.CreateClient();
        var foreign = TokenOf(await SaveAsync(visitor, otherSlug, Body(other.MenuId, Guid.NewGuid(), (other.PlovItemId, 1))));
        var old = TokenOf(await SaveAsync(visitor, slug, Body(world.MenuId, Guid.NewGuid(), (world.PlovItemId, 1))));
        await ExpireAsync(old);

        foreach (var payload in new[] { "w_" + foreign, "w_" + old, "w_", "w_no-such-cart", "w_%' OR 1=1" })
        {
            var (text, url) = await StartAsync(world.Cook, User(ApiSeed.NextTelegramId()), payload);
            Assert.StartsWith("Assalomu alaykum!", text, StringComparison.Ordinal);
            Assert.Equal($"{ApiFactory.MiniAppUrl}?b={world.Cook.BotId}", url);
        }

        var own = TokenOf(await SaveAsync(visitor, slug, Body(world.MenuId, Guid.NewGuid(), (world.PlovItemId, 1))));
        var (toCook, _) = await StartAsync(world.Cook, User(world.Cook.OwnerTelegramId), "w_" + own);
        Assert.DoesNotContain("savatingiz", toCook, StringComparison.Ordinal);
    }

    /// <summary>Criterion 13: the Mini App reads what was chosen, before there is a profile; criterion 24's "opened" is counted once.</summary>
    [Fact]
    public async Task TheMiniApp_ReadsTheCart_AndItIsCountedOnce()
    {
        var (world, slug) = await OpenAsync();
        using var visitor = fixture.CreateClient();
        var token = TokenOf(await SaveAsync(visitor, slug, Body(world.MenuId, Guid.NewGuid(), (world.PlovItemId, 2), (world.SaladItemId, 1))));
        var customer = await CustomerApi.CustomerAsync(Services, world, withProfile: false);
        using var client = fixture.CreateClient(customer.Token);

        var carts = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => CustomerApi.GetAsync<CustomerWebCartResponse>(Services, client, $"/api/customer/web-carts/{token}")));

        Assert.All(carts, cart =>
        {
            Assert.Equal(world.MenuId, cart.MenuId);
            Assert.Equal([new WebCartLine(world.PlovItemId, 2), new WebCartLine(world.SaladItemId, 1)], cart.Lines);
        });
        Assert.Equal((0, 0, 1), await DayAsync(world.Cook.CookId));
        Assert.Equal(0, await CustomerApi.SoldAsync(Services, world.PlovItemId)); // criterion 18: nothing is held for it
    }

    [Fact]
    public async Task AnotherCooksCart_AnOldOneAndAMadeUpOne_AreNotFound()
    {
        var (world, slug) = await OpenAsync();
        var (other, _) = await OpenAsync();
        using var visitor = fixture.CreateClient();
        var token = TokenOf(await SaveAsync(visitor, slug, Body(world.MenuId, Guid.NewGuid(), (world.PlovItemId, 1))));
        using var stranger = fixture.CreateClient((await CustomerApi.CustomerAsync(Services, other)).Token);
        using var own = fixture.CreateClient((await CustomerApi.CustomerAsync(Services, world)).Token);

        using var foreign = await stranger.GetAsync($"/api/customer/web-carts/{token}", Ct);
        using var unknown = await own.GetAsync("/api/customer/web-carts/no-such-cart", Ct);
        await ExpireAsync(token);
        using var old = await own.GetAsync($"/api/customer/web-carts/{token}", Ct);

        Assert.All(new[] { foreign, unknown, old }, response => Assert.Equal(HttpStatusCode.NotFound, response.StatusCode));
        Assert.Null(await DayAsync(world.Cook.CookId));
    }

    /// <summary>Criterion 17: only a cart of this menu at this cook marks the order, and none stops it.</summary>
    [Fact]
    public async Task AnOrderFromACart_IsMarked_AndAMadeUpTokenStopsNothing()
    {
        var (world, slug) = await OpenAsync();
        var (other, otherSlug) = await OpenAsync();
        using var visitor = fixture.CreateClient();
        var token = TokenOf(await SaveAsync(visitor, slug, Body(world.MenuId, Guid.NewGuid(), (world.PlovItemId, 1))));
        var foreign = TokenOf(await SaveAsync(visitor, otherSlug, Body(other.MenuId, Guid.NewGuid(), (other.PlovItemId, 1))));

        Assert.Equal("site", await OrderAsync(world, token));
        Assert.Null(await OrderAsync(world, foreign));
        Assert.Null(await OrderAsync(world, "no-such-cart"));
        Assert.Null(await OrderAsync(world, null));
    }

    /// <summary>Criterion 25: a day's numbers, whoever counts at once.</summary>
    [Fact]
    public async Task VisitsAndHandOffs_AreCountedPerDay()
    {
        var (world, slug) = await OpenAsync();
        using var visitor = fixture.CreateClient();

        var answers = await Task.WhenAll(Enumerable.Range(0, 9).Select(number =>
            PostAsync(visitor, slug, "/events", new { kind = number < 6 ? "visit" : "handoff" })));
        using var unknown = await PostAsync(visitor, slug, "/events", new { kind = "order" });

        Assert.All(answers, answer => Assert.Equal(HttpStatusCode.NoContent, answer.StatusCode));
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        Assert.Equal((6, 3, 0), await DayAsync(world.Cook.CookId));
        foreach (var answer in answers)
        {
            answer.Dispose();
        }
    }

    /// <summary>Criterion 27: one address, and one site whatever the addresses.</summary>
    [Theory]
    [InlineData(AddressLimitOptions.SectionName + ":StoreCarts", "/carts")]
    [InlineData(AddressLimitOptions.SectionName + ":StoreEvents", "/events")]
    [InlineData(StoreOptions.SectionName + ":CartsPerMinute", "/carts")]
    public async Task WritingIsLimited(string setting, string path)
    {
        var (world, slug) = await OpenAsync();
        await using var factory = new ApiFactory(fixture.ConnectionString, new Dictionary<string, string?> { [setting] = "2" });
        using var visitor = factory.CreateClient();
        object body = path == "/carts" ? Body(world.MenuId, Guid.NewGuid(), (world.PlovItemId, 1)) : new { kind = "visit" };

        var statuses = new List<bool>();
        for (var i = 0; i < 3; i++)
        {
            using var response = await PostAsync(visitor, slug, path, body);
            statuses.Add(response.StatusCode == HttpStatusCode.TooManyRequests);
        }

        Assert.Equal([false, false, true], statuses);
        Assert.Equal(HttpStatusCode.OK, (await StoreApi.GetAsync(visitor, slug)).Status); // reading goes on
    }

    [Fact]
    public async Task AHugeBody_IsRefused()
    {
        var (world, slug) = await OpenAsync();
        using var visitor = fixture.CreateClient();

        using var response = await PostAsync(visitor, slug, "/carts", new { menuId = world.MenuId, clientRequestId = Guid.NewGuid(), note = new string('a', 20_000) });

        Assert.True(response.StatusCode is HttpStatusCode.RequestEntityTooLarge or HttpStatusCode.BadRequest, $"{response.StatusCode}");
    }

    [Fact]
    public async Task OldCarts_AreDeleted_AndTheOrderKeepsItsMark()
    {
        var (world, slug) = await OpenAsync();
        using var visitor = fixture.CreateClient();
        var old = TokenOf(await SaveAsync(visitor, slug, Body(world.MenuId, Guid.NewGuid(), (world.PlovItemId, 1))));
        await SaveAsync(visitor, slug, Body(world.MenuId, Guid.NewGuid(), (world.PlovItemId, 2)));
        Assert.Equal("site", await OrderAsync(world, old));
        await ExpireAsync(old);

        await using (var scope = Services.CreateAsyncScope())
        {
            await ActivatorUtilities.CreateInstance<CleanupExpiredLinksJob>(scope.ServiceProvider).RunAsync(Ct);
        }

        Assert.DoesNotContain(old, Assert.Single(await RowsAsync(world)).Token, StringComparison.Ordinal);
        await using var check = Services.CreateAsyncScope();
        Assert.Equal(OrderSource.Site, await check.ServiceProvider.GetRequiredService<PreppaDbContext>().Orders.IgnoreQueryFilters()
            .Where(order => order.MenuId == world.MenuId).Select(order => order.Source).SingleAsync(Ct));
    }

    private async Task<(CustomerWorld World, string Slug)> OpenAsync()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: 20);
        return (world, await StoreApi.OpenAsync(Services, world.Cook.CookId));
    }

    private static object Body(long menuId, Guid cart, params (long Item, int Qty)[] lines) => new
    {
        menuId,
        clientRequestId = cart,
        lines = lines.Select(line => new { menuItemId = line.Item, qty = line.Qty }).ToArray(),
    };

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string slug, string path, object body) =>
        client.PostAsJsonAsync($"https://{slug}{StoreApi.HostSuffix}/api/store{path}", body, Ct);

    private async Task<string> SaveAsync(HttpClient client, string slug, object body)
    {
        using var response = await PostAsync(client, slug, "/carts", body);
        return (await CustomerApi.ReadAsync<StoreCartResponse>(Services, response)).TelegramUrl;
    }

    private static string TokenOf(string url) => url[(url.IndexOf("=w_", StringComparison.Ordinal) + 3)..];

    private async Task<List<WebCart>> RowsAsync(CustomerWorld world)
    {
        await using var scope = Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<PreppaDbContext>().WebCarts.IgnoreQueryFilters().AsNoTracking()
            .Where(cart => cart.CookId == world.Cook.CookId).ToListAsync(Ct);
    }

    private Task ExpireAsync(string token) => StoreApi.WriteAsync(Services, db => db.WebCarts.IgnoreQueryFilters().Where(cart => cart.Token == token)
        .ExecuteUpdateAsync(set => set.SetProperty(cart => cart.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)), Ct));

    private async Task<(int Visits, int Carts, int Opened)?> DayAsync(long cookId)
    {
        await using var scope = Services.CreateAsyncScope();
        var today = TashkentTime.Today(DateTimeOffset.UtcNow);
        var day = await scope.ServiceProvider.GetRequiredService<PreppaDbContext>().CookSiteDays.IgnoreQueryFilters().AsNoTracking()
            .SingleOrDefaultAsync(row => row.CookId == cookId && row.Date == today, Ct);
        return day is null ? null : (day.Visits, day.Carts, day.CartsOpened);
    }

    private async Task<(string Text, string Url)> StartAsync(SeededCook cook, JsonObject user, string payload)
    {
        using var client = fixture.CreateClient();
        using var response = await TelegramUpdates.PostAsync(client, cook.BotId, cook.WebhookSecret, TelegramUpdates.Text(user, "/start " + payload), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var reply = (await Outbox.MessagesAsync(fixture.Factory, cook.BotId, user["id"]!.GetValue<long>())).Single();
        return (reply.Field("text")!, reply.Json("reply_markup")!["inline_keyboard"]![0]![0]!["web_app"]!["url"]!.GetValue<string>());
    }

    /// <summary>A new customer orders one Plov; answers what the cook's order card says about where it came from.</summary>
    private async Task<string?> OrderAsync(CustomerWorld world, string? webCart)
    {
        using var client = fixture.CreateClient((await CustomerApi.CustomerAsync(Services, world)).Token);
        var body = System.Text.Json.JsonSerializer.SerializeToNode(CustomerApi.OrderBody(lines: [(world.PlovItemId, 1)]))!;
        body["webCart"] = webCart;
        using var response = await CustomerApi.PlaceAsync(client, world.MenuId, body);
        var placed = await CustomerApi.ReadAsync<CustomerPlacedOrderResponse>(Services, response);

        using var cook = fixture.CreateClient(CustomerApi.CookToken(Services, world.Cook));
        var orders = (await cook.GetFromJsonAsync<JsonNode>($"/api/cook/menus/{world.MenuId}/orders", Ct))!;
        var rows = orders as JsonArray ?? orders["orders"]!.AsArray();
        return rows.Single(row => row!["id"]!.GetValue<long>() == placed.Order.Id)!["source"]?.GetValue<string>();
    }
}
