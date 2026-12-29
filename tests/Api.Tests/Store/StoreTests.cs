using System.Net;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Store;
using Preppa.Api.Tests.Customers;
using Preppa.Api.Tests.Seed;
using Preppa.Domain;
using Preppa.Domain.Cooks;
using Preppa.Domain.Delivery;
using Preppa.Domain.Menus;

namespace Preppa.Api.Tests.Store;

/// <summary>What a cook's public site answers (docs/superpowers/specs/2026-12-29-cook-site.md, criteria 1–4 and 10).</summary>
public sealed class StoreTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IServiceProvider Services => fixture.Services;

    [Fact]
    public async Task OpenSite_ShowsTheCookWithoutASignIn()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: 5);
        var slug = await StoreApi.OpenAsync(Services, world.Cook.CookId, site =>
        {
            site.About = "Uy taomlari";
            site.Instagram = "aziza.osh";
            site.Accent = SiteAccent.Teal;
        });
        using var visitor = fixture.CreateClient();

        var store = await StoreApi.ReadAsync<StoreResponse>(Services, visitor, slug);
        var menu = await StoreApi.ReadAsync<StoreMenuResponse>(Services, visitor, slug, $"/menus/{world.MenuId}");
        var dishes = await StoreApi.ReadAsync<List<StoreDish>>(Services, visitor, slug, "/dishes");

        Assert.Equal(($"Cook {world.Cook.BotId}", "Uy taomlari", "https://www.instagram.com/aziza.osh/", SiteAccent.Teal), (store.Name, store.About, store.InstagramUrl, store.Accent));
        Assert.Equal($"cook_{world.Cook.BotId}_bot", store.BotUsername);
        Assert.Equal((DeliveryMode.Fixed, 5_000L, false), (store.Delivery.Mode, store.Delivery.FixedFee, store.Delivery.Pickup));
        Assert.Equal(TashkentTime.Today(DateTimeOffset.UtcNow), store.Today);
        Assert.Equal((world.MenuId, true), Assert.Single(store.Days) switch { var day => (day.Id, day.AcceptingOrders) });
        Assert.True(menu.AcceptingOrders);
        Assert.Equal([("Plov", 30_000L, 5), ("Salat", 12_000L, (int?)null)], menu.Items.Select(item => (item.Name, item.Price, item.Remaining)).OrderBy(item => item.Name));
        Assert.Equal(["Plov", "Salat"], dishes.Select(dish => dish.Name).Order());
    }

    /// <summary>Criterion 2: the answer does not tell whether there is such a cook.</summary>
    [Fact]
    public async Task UnknownClosedAndReservedNames_AreTheSame404()
    {
        var closed = await ApiSeed.SeedCookAsync(Services);
        var closedSlug = await StoreApi.OpenAsync(Services, closed.CookId, site => site.Enabled = false);
        using var visitor = fixture.CreateClient();

        var answers = new List<(HttpStatusCode, string)>();
        foreach (var slug in new[] { "nobody-has-this", closedSlug, "admin", "app", "no.such", "xn--80ak6aa92e", "ab" })
        {
            var (status, body) = await StoreApi.GetAsync(visitor, slug);
            var problem = JsonNode.Parse(body)!.AsObject();
            problem.Remove("traceId");
            answers.Add((status, problem.ToJsonString()));
        }

        Assert.Equal(HttpStatusCode.NotFound, Assert.Single(answers.Distinct()).Item1);
        foreach (var host in new[] { "preppa.test", "example.com", "localhost" })
        {
            using var response = await visitor.GetAsync($"https://{host}/api/store", Ct);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }

    /// <summary>Criterion 3: a suspended cook's site shows nothing; one the nightly check called churned can still sell.</summary>
    [Fact]
    public async Task SuspendedCook_Is503OnEveryRoute_ChurnedCookWorks()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var slug = await StoreApi.OpenAsync(Services, world.Cook.CookId);
        using var visitor = fixture.CreateClient();

        await SetStatusAsync(CookStatus.Suspended);
        foreach (var path in new[] { "", $"/menus/{world.MenuId}", "/dishes" })
        {
            var (status, body) = await StoreApi.GetAsync(visitor, slug, path);
            Assert.Equal((HttpStatusCode.ServiceUnavailable, "site_unavailable"), (status, JsonNode.Parse(body)!["code"]!.GetValue<string>()));
            Assert.DoesNotContain("Plov", body, StringComparison.Ordinal);
        }

        await SetStatusAsync(CookStatus.Churned);
        Assert.Equal(HttpStatusCode.OK, (await StoreApi.GetAsync(visitor, slug)).Status);

        Task SetStatusAsync(CookStatus status) => StoreApi.WriteAsync(Services, db => db.Cooks.IgnoreQueryFilters()
            .Where(cook => cook.Id == world.Cook.CookId).ExecuteUpdateAsync(set => set.SetProperty(cook => cook.Status, status), Ct));
    }

    /// <summary>Criterion 4.</summary>
    [Fact]
    public async Task UnpublishedAndPastMenus_ArchivedDishesAndHiddenRows_AreNotThere()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var slug = await StoreApi.OpenAsync(Services, world.Cook.CookId);
        var today = TashkentTime.Today(DateTimeOffset.UtcNow);
        var hiddenIds = new List<long>();
        long setRow = 0;
        await StoreApi.WriteAsync(Services, async db =>
        {
            DailyMenu Menu(int day, MenuStatus status) => new()
            {
                CookId = world.Cook.CookId, Date = today.AddDays(day), DeadlineAt = DateTimeOffset.UtcNow.AddDays(day), Status = status,
            };
            DailyMenu[] hidden = [Menu(1, MenuStatus.Draft), Menu(2, MenuStatus.Scheduled), Menu(3, MenuStatus.Cancelled), Menu(-1, MenuStatus.Closed)];
            db.AddRange(hidden);
            db.Add(new Dish { CookId = world.Cook.CookId, Name = "Arxiv osh", Category = DishCategory.SecondCourse, Price = 1_000, Archived = true });

            // The salad only as a part of a set.
            (await db.DailyMenuItems.IgnoreQueryFilters().SingleAsync(row => row.Id == world.SaladItemId, Ct)).Listed = false;
            var set = new DailyMenuItem { CookId = world.Cook.CookId, MenuId = world.MenuId, SetId = world.SetId, Price = 38_000 };
            db.Add(set);
            await db.SaveChangesAsync(Ct);
            db.Add(new DailyMenuSetItem { CookId = world.Cook.CookId, MenuItemId = set.Id, DishId = world.SaladDishId, Qty = 1 });
            await db.SaveChangesAsync(Ct);
            hiddenIds.AddRange(hidden.Select(menu => menu.Id));
            setRow = set.Id;
        });
        using var visitor = fixture.CreateClient();

        Assert.Equal([world.MenuId], (await StoreApi.ReadAsync<StoreResponse>(Services, visitor, slug)).Days.Select(day => day.Id));
        Assert.All(await Task.WhenAll(hiddenIds.Select(id => StoreApi.GetAsync(visitor, slug, $"/menus/{id}"))), answer => Assert.Equal(HttpStatusCode.NotFound, answer.Status));
        Assert.Equal([setRow, world.PlovItemId], await StoreApi.RowsAsync(Services, visitor, slug, world.MenuId));
        Assert.DoesNotContain("Arxiv osh", (await StoreApi.GetAsync(visitor, slug, "/dishes")).Body, StringComparison.Ordinal);
    }

    /// <summary>Criterion 10: after the deadline the day is still shown and takes no orders, by the server's clock.</summary>
    [Fact]
    public async Task AfterTheDeadline_TheDayTakesNoOrders()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, deadline: DateTimeOffset.UtcNow.AddMinutes(-1));
        var slug = await StoreApi.OpenAsync(Services, world.Cook.CookId);
        using var visitor = fixture.CreateClient();

        Assert.False(Assert.Single((await StoreApi.ReadAsync<StoreResponse>(Services, visitor, slug)).Days).AcceptingOrders);
        Assert.False((await StoreApi.ReadAsync<StoreMenuResponse>(Services, visitor, slug, $"/menus/{world.MenuId}")).AcceptingOrders);
    }

    /// <summary>The order button's plain link: the Mini App at once where the bot has a main one, else the bot's chat.</summary>
    [Fact]
    public async Task OpenDay_HasALinkToItsMenuInTheBot_AClosedOneNone()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var closed = await CustomerApi.SeedWorldAsync(Services, deadline: DateTimeOffset.UtcNow.AddMinutes(-1));
        var slug = await StoreApi.OpenAsync(Services, world.Cook.CookId);
        var closedSlug = await StoreApi.OpenAsync(Services, closed.Cook.CookId);
        using var visitor = fixture.CreateClient();

        Assert.Equal($"https://t.me/cook_{world.Cook.BotId}_bot?start=m_{world.MenuId}", await UrlAsync(slug));
        Assert.Null(await UrlAsync(closedSlug));

        await StoreApi.WriteAsync(Services, db => db.CookBots.IgnoreQueryFilters().Where(bot => bot.CookId == world.Cook.CookId)
            .ExecuteUpdateAsync(set => set.SetProperty(bot => bot.HasMainWebApp, true), Ct));
        Assert.Equal($"https://t.me/cook_{world.Cook.BotId}_bot?startapp=m_{world.MenuId}", await UrlAsync(slug));

        await StoreApi.WriteAsync(Services, db => db.CookBots.IgnoreQueryFilters().Where(bot => bot.CookId == world.Cook.CookId)
            .ExecuteUpdateAsync(set => set.SetProperty(bot => bot.Status, CookBotStatus.TokenRevoked), Ct));
        Assert.Null(await UrlAsync(slug));

        async Task<string?> UrlAsync(string name) => Assert.Single((await StoreApi.ReadAsync<StoreResponse>(Services, visitor, name)).Days).OrderUrl;
    }

    /// <summary>§9.1: without a working bot the site shows the menu but names no bot to order in.</summary>
    [Fact]
    public async Task WithoutAWorkingBot_NoBotIsNamed()
    {
        var cook = await ApiSeed.SeedCookAsync(Services, status: CookBotStatus.TokenRevoked);
        var slug = await StoreApi.OpenAsync(Services, cook.CookId);
        using var visitor = fixture.CreateClient();

        var store = await StoreApi.ReadAsync<StoreResponse>(Services, visitor, slug);

        Assert.Null(store.BotUsername);
        Assert.Empty(store.Days);
    }

    [Fact]
    public async Task ServerWithoutSites_HasNone()
    {
        var cook = await ApiSeed.SeedCookAsync(Services);
        var slug = await StoreApi.OpenAsync(Services, cook.CookId);
        await using var factory = new ApiFactory(fixture.ConnectionString, new Dictionary<string, string?> { ["Store:HostSuffix"] = "" });
        using var visitor = factory.CreateClient();

        Assert.Equal(HttpStatusCode.NotFound, (await StoreApi.GetAsync(visitor, slug)).Status);
    }

    [Theory]
    [InlineData("", true)]
    [InlineData(".preppa.uz", true)]
    [InlineData("-preppa.neutron.uz", true)]
    [InlineData("preppa.uz", false)]
    [InlineData(".uz", false)]
    [InlineData("https://.preppa.uz", false)]
    [InlineData(".Preppa.uz", false)]
    public void HostSuffix_IsWhatFollowsTheName(string suffix, bool valid) => Assert.Equal(valid, new StoreOptions { HostSuffix = suffix }.HasValidHostSuffix);
}
