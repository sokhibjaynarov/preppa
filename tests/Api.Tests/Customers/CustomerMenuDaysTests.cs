using System.Net;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Customers;
using Oshpazim.Domain.Menus;
using static Oshpazim.Api.Tests.Customers.MenuDays;

namespace Oshpazim.Api.Tests.Customers;

/// <summary>
/// The customer's day chips (<c>GET /api/customer/menus/available</c>): every published menu from today on (Tashkent), a
/// future one as soon as the cook publishes it, plus an earlier day's menu still open (its deadline extended past
/// midnight). Drafts, scheduled and cancelled menus never show; another cook's menus never show.
/// </summary>
public sealed class CustomerMenuDaysTests(ApiPostgresFixture fixture)
{
    private const string Url = "/api/customer/menus/available";

    private IServiceProvider Services => fixture.Services;

    [Fact]
    public async Task Available_TodayAndLaterPublishedMenus_InDateOrder_UnpublishedAndPastLeftOut()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var tomorrow = await AddAsync(Services, world, Day(1), MenuStatus.Open);
        await AddAsync(Services, world, Day(2), MenuStatus.Draft);
        await AddAsync(Services, world, Day(3), MenuStatus.Scheduled);
        await AddAsync(Services, world, Day(4), MenuStatus.Cancelled);
        var closedEarly = await AddAsync(Services, world, Day(5), MenuStatus.Closed);
        await AddAsync(Services, world, Day(-1), MenuStatus.Closed);
        await AddAsync(Services, world, Day(-2), MenuStatus.Delivered);
        var customer = await CustomerApi.CustomerAsync(Services, world);
        using var client = fixture.CreateClient(customer.Token);

        var days = await CustomerApi.GetAsync<CustomerMenuDaysResponse>(Services, client, Url);

        Assert.Equal(Day(0), days.Today);
        Assert.Equal(
            [(world.MenuId, Day(0), MenuStatus.Open, true), (tomorrow.MenuId, Day(1), MenuStatus.Open, true), (closedEarly.MenuId, Day(5), MenuStatus.Closed, false)],
            days.Menus.Select(menu => (menu.Id, menu.Date, menu.Status, menu.AcceptingOrders)));
        Assert.Equal(At(Day(1), 11), days.Menus[1].DeadlineAt);
        Assert.All(days.Menus, menu => Assert.Null(menu.MyOrderId));
    }

    [Fact]
    public async Task Available_TodayClosed_TomorrowOpen_BothListed_AndTomorrowTakesOrders()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        await SetStatusAsync(Services, world.MenuId, MenuStatus.Closed);
        var tomorrow = await AddAsync(Services, world, Day(1), MenuStatus.Open);
        var customer = await CustomerApi.CustomerAsync(Services, world);
        using var client = fixture.CreateClient(customer.Token);

        var days = await CustomerApi.GetAsync<CustomerMenuDaysResponse>(Services, client, Url);
        using var placed = await CustomerApi.PlaceAsync(client, tomorrow.MenuId, CustomerApi.OrderBody(lines: [(tomorrow.PlovItemId, 2)]));
        var after = await CustomerApi.GetAsync<CustomerMenuDaysResponse>(Services, client, Url);

        Assert.Equal([(world.MenuId, false), (tomorrow.MenuId, true)], days.Menus.Select(menu => (menu.Id, menu.AcceptingOrders)));
        Assert.Equal(HttpStatusCode.Created, placed.StatusCode);
        Assert.Null(after.Menus[0].MyOrderId);
        Assert.NotNull(after.Menus[1].MyOrderId);
        Assert.Equal(2, await CustomerApi.SoldAsync(Services, tomorrow.PlovItemId));
    }

    [Fact]
    public async Task Available_MyOrderId_IsTheSessionCustomersOwnOnly()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var tomorrow = await AddAsync(Services, world, Day(1), MenuStatus.Open);
        var buyer = await CustomerApi.CustomerAsync(Services, world);
        var colleague = await CustomerApi.CustomerAsync(Services, world);
        using var buyerClient = fixture.CreateClient(buyer.Token);
        using (var placed = await CustomerApi.PlaceAsync(buyerClient, tomorrow.MenuId, CustomerApi.OrderBody(lines: [(tomorrow.PlovItemId, 1)])))
        {
            Assert.Equal(HttpStatusCode.Created, placed.StatusCode);
        }

        using var colleagueClient = fixture.CreateClient(colleague.Token);
        var mine = await CustomerApi.GetAsync<CustomerMenuDaysResponse>(Services, buyerClient, Url);
        var theirs = await CustomerApi.GetAsync<CustomerMenuDaysResponse>(Services, colleagueClient, Url);

        Assert.NotNull(mine.Menus.Single(menu => menu.Id == tomorrow.MenuId).MyOrderId);
        Assert.All(theirs.Menus, menu => Assert.Null(menu.MyOrderId));
    }

    [Fact]
    public async Task Available_WithoutAProfile_IsReadable()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        await AddAsync(Services, world, Day(1), MenuStatus.Open);
        var visitor = await CustomerApi.CustomerAsync(Services, world, withProfile: false);
        using var client = fixture.CreateClient(visitor.Token);

        var days = await CustomerApi.GetAsync<CustomerMenuDaysResponse>(Services, client, Url);

        Assert.Equal(2, days.Menus.Count);
    }

    [Fact]
    public async Task Available_AnotherCooksMenus_AreNeverListed()
    {
        var mine = await CustomerApi.SeedWorldAsync(Services);
        var theirs = await CustomerApi.SeedWorldAsync(Services);
        var theirTomorrow = await AddAsync(Services, theirs, Day(1), MenuStatus.Open);
        var customer = await CustomerApi.CustomerAsync(Services, mine);
        using var client = fixture.CreateClient(customer.Token);

        var days = await CustomerApi.GetAsync<CustomerMenuDaysResponse>(Services, client, Url);

        Assert.Equal([mine.MenuId], days.Menus.Select(menu => menu.Id));
        Assert.DoesNotContain(days.Menus, menu => menu.Id == theirs.MenuId || menu.Id == theirTomorrow.MenuId);
    }

    [Fact]
    public async Task Available_YesterdaysMenuExtendedPastMidnight_IsStillListedAndTakesOrders()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var late = await AddAsync(Services, world, Day(-1), MenuStatus.Open, deadline: DateTimeOffset.UtcNow.AddMinutes(10));
        await AddAsync(Services, world, Day(-2), MenuStatus.Closed);
        var customer = await CustomerApi.CustomerAsync(Services, world);
        using var client = fixture.CreateClient(customer.Token);

        var days = await CustomerApi.GetAsync<CustomerMenuDaysResponse>(Services, client, Url);
        using var placed = await CustomerApi.PlaceAsync(client, late.MenuId, CustomerApi.OrderBody(lines: [(late.PlovItemId, 1)]));

        Assert.Equal([(late.MenuId, Day(-1), true), (world.MenuId, Day(0), true)], days.Menus.Select(menu => (menu.Id, menu.Date, menu.AcceptingOrders)));
        Assert.Equal(HttpStatusCode.Created, placed.StatusCode);
    }

    /// <summary>
    /// At 23:59 Tashkent today's closed menu is still "today"; at 00:01 it is yesterday's and drops out, and tomorrow's
    /// menu becomes today's. The server's clock decides the day, not the phone's.
    /// </summary>
    [Fact]
    public async Task Available_MidnightRollover_TheDayMovesOnWithTheServerClock()
    {
        var day = Day(1);
        var clock = new ManualTimeProvider(At(day, 23, 59));
        await using var factory = new ApiFactory(fixture.ConnectionString, null, builder => builder.ConfigureTestServices(
            services => services.AddSingleton<TimeProvider>(clock)));
        var world = await CustomerApi.SeedWorldAsync(Services);
        await SetStatusAsync(Services, world.MenuId, MenuStatus.Closed);
        var closedDay = await AddAsync(Services, world, day, MenuStatus.Closed, deadline: At(day, 11));
        var nextDay = await AddAsync(Services, world, day.AddDays(1), MenuStatus.Open, deadline: At(day.AddDays(1), 11));
        var customer = await CustomerApi.CustomerAsync(Services, world);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", customer.Token);

        var before = await CustomerApi.GetAsync<CustomerMenuDaysResponse>(factory.Services, client, Url);
        clock.UtcNow = At(day.AddDays(1), 0, 1);
        var after = await CustomerApi.GetAsync<CustomerMenuDaysResponse>(factory.Services, client, Url);

        Assert.Equal(day, before.Today);
        Assert.Equal([closedDay.MenuId, nextDay.MenuId], before.Menus.Select(menu => menu.Id));
        Assert.Equal(day.AddDays(1), after.Today);
        Assert.Equal([(nextDay.MenuId, true)], after.Menus.Select(menu => (menu.Id, menu.AcceptingOrders)));
    }
}
