using System.Net;
using Oshpazim.Api.Cooks;
using Oshpazim.Api.Tests.Customers;
using Oshpazim.Domain.Menus;
using static Oshpazim.Api.Tests.Customers.MenuDays;

namespace Oshpazim.Api.Tests.Cooks;

/// <summary>
/// "Bugun" also lists the later menus ("Kelgusi menyular", with today's menu or without it) and an earlier day's menu still
/// open after its deadline was extended past midnight: the cook's orders day switcher is built from these.
/// </summary>
public sealed class TodayUpcomingTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    [Fact]
    public async Task Today_WithTodaysMenu_StillListsTheLaterMenus_WithTheirOrders_CancelledAndPastLeftOut()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var tomorrow = await AddAsync(Services, world, Day(1), MenuStatus.Open);
        var draft = await AddAsync(Services, world, Day(2), MenuStatus.Draft);
        await AddAsync(Services, world, Day(3), MenuStatus.Cancelled);
        await AddAsync(Services, world, Day(-1), MenuStatus.Closed);
        var customer = await CustomerApi.CustomerAsync(Services, world);
        using (var customerClient = fixture.CreateClient(customer.Token))
        using (var placed = await CustomerApi.PlaceAsync(customerClient, tomorrow.MenuId, CustomerApi.OrderBody(lines: [(tomorrow.PlovItemId, 2)])))
        {
            Assert.Equal(HttpStatusCode.Created, placed.StatusCode);
        }

        using var cook = fixture.CreateClient(CustomerApi.CookToken(Services, world.Cook));
        var today = await CustomerApi.GetAsync<TodayResponse>(Services, cook, "/api/cook/today");

        Assert.Equal(world.MenuId, today.Menu!.Id);
        Assert.Equal(0, today.Orders); // tomorrow's order is not today's
        Assert.Equal(
            [(tomorrow.MenuId, Day(1), MenuStatus.Open, 1), (draft.MenuId, Day(2), MenuStatus.Draft, 0)],
            today.Upcoming.Select(menu => (menu.Id, menu.Date, menu.Status, menu.Orders)));
        Assert.True(today.Upcoming[0].Total >= 60_000, $"2 portions of 30 000: {today.Upcoming[0].Total}");
        Assert.Empty(today.StillOpen);
    }

    [Fact]
    public async Task Today_WithoutTodaysMenu_ListsEveryLaterMenu()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        await SetStatusAsync(Services, world.MenuId, MenuStatus.Cancelled);
        var tomorrow = await AddAsync(Services, world, Day(1), MenuStatus.Open);
        var later = await AddAsync(Services, world, Day(4), MenuStatus.Scheduled);
        using var cook = fixture.CreateClient(CustomerApi.CookToken(Services, world.Cook));

        var today = await CustomerApi.GetAsync<TodayResponse>(Services, cook, "/api/cook/today");

        Assert.Null(today.Menu);
        Assert.Equal(tomorrow.MenuId, today.Next!.Id);
        Assert.Equal([tomorrow.MenuId, later.MenuId], today.Upcoming.Select(menu => menu.Id));
    }

    [Fact]
    public async Task Today_YesterdaysMenuExtendedPastMidnight_IsStillOpen_UntilItCloses()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var late = await AddAsync(Services, world, Day(-1), MenuStatus.Open, deadline: DateTimeOffset.UtcNow.AddMinutes(10));
        await AddAsync(Services, world, Day(-2), MenuStatus.Closed);
        using var cook = fixture.CreateClient(CustomerApi.CookToken(Services, world.Cook));

        var open = await CustomerApi.GetAsync<TodayResponse>(Services, cook, "/api/cook/today");
        await SetStatusAsync(Services, late.MenuId, MenuStatus.Closed);
        var closed = await CustomerApi.GetAsync<TodayResponse>(Services, cook, "/api/cook/today");

        var still = Assert.Single(open.StillOpen);
        Assert.Equal((late.MenuId, Day(-1), MenuStatus.Open), (still.Id, still.Date, still.Status));
        Assert.Equal(world.MenuId, open.Menu!.Id);
        Assert.Empty(closed.StillOpen);
    }

    [Fact]
    public async Task Today_AnotherCooksMenus_AreNeverListed()
    {
        var mine = await CustomerApi.SeedWorldAsync(Services);
        var theirs = await CustomerApi.SeedWorldAsync(Services);
        await AddAsync(Services, theirs, Day(1), MenuStatus.Open);
        await AddAsync(Services, theirs, Day(-1), MenuStatus.Open, deadline: DateTimeOffset.UtcNow.AddMinutes(10));
        using var cook = fixture.CreateClient(CustomerApi.CookToken(Services, mine.Cook));

        var today = await CustomerApi.GetAsync<TodayResponse>(Services, cook, "/api/cook/today");

        Assert.Empty(today.Upcoming);
        Assert.Empty(today.StillOpen);
    }
}
