using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Analytics;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Orders;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Views;
using Oshpazim.Infrastructure.Tests.Tenancy;

namespace Oshpazim.Infrastructure.Tests.Stats;

/// <summary>SPEC "Metrikalar ta'riflari": v_cook_daily_stats (cook_id, date, menu_published, orders, gmv, unique_customers).</summary>
public sealed class CookDailyStatsViewTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Stats_CountNonCancelledOrdersAndSumTotals()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        var day = new DateOnly(2026, 6, 1);
        var lunchtime = new DateTimeOffset(2026, 6, 1, 2, 0, 0, TimeSpan.Zero); // 07:00 in Tashkent

        await using (var db = fixture.CreateContext(cookId: null))
        {
            var menuId = await AddMenuAsync(db, graph, day, MenuStatus.Open);
            await AddOrderAsync(db, graph, menuId, total: 30_000, lunchtime);
            await AddOrderAsync(db, graph, menuId, total: 45_000, lunchtime);
            await AddOrderAsync(db, graph, menuId, total: 50_000, lunchtime, OrderStatus.Cancelled);
        }

        var stats = await StatsAsync(graph);

        var row = Assert.Single(stats, s => s.Date == day);
        Assert.True(row.MenuPublished);
        Assert.Equal(2, row.Orders);
        Assert.Equal(75_000, row.Gmv);
        Assert.Equal(2, row.UniqueCustomers);
    }

    [Fact]
    public async Task Stats_AssignOrdersToTashkentDate()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        var day = new DateOnly(2026, 6, 10);

        await using (var db = fixture.CreateContext(cookId: null))
        {
            var menuId = await AddMenuAsync(db, graph, day, MenuStatus.Open);

            // 23:30 in Tashkent on 10 June (18:30 UTC): counts on 10 June.
            await AddOrderAsync(db, graph, menuId, total: 30_000, new DateTimeOffset(2026, 6, 10, 18, 30, 0, TimeSpan.Zero));

            // 00:30 in Tashkent on 11 June, still 10 June in UTC (19:30): counts on 11 June.
            await AddOrderAsync(db, graph, menuId, total: 40_000, new DateTimeOffset(2026, 6, 10, 19, 30, 0, TimeSpan.Zero));
        }

        var stats = await StatsAsync(graph);

        var tenth = Assert.Single(stats, s => s.Date == day);
        var eleventh = Assert.Single(stats, s => s.Date == day.AddDays(1));
        Assert.Equal((1, 30_000), (tenth.Orders, tenth.Gmv));
        Assert.Equal((1, 40_000), (eleventh.Orders, eleventh.Gmv));
        Assert.False(eleventh.MenuPublished);
    }

    [Fact]
    public async Task Stats_UniqueCustomers_CountsDistinctCustomersPerDay()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        var day = new DateOnly(2026, 6, 20);
        var afternoon = new DateTimeOffset(2026, 6, 20, 10, 0, 0, TimeSpan.Zero); // 15:00 in Tashkent

        await using (var db = fixture.CreateContext(cookId: null))
        {
            // One customer orders today's and tomorrow's menu on the same afternoon.
            var today = await AddMenuAsync(db, graph, day, MenuStatus.Open);
            var tomorrow = await AddMenuAsync(db, graph, day.AddDays(1), MenuStatus.Open);
            await AddOrderAsync(db, graph, today, total: 30_000, afternoon, customerId: graph.CookCustomerId);
            await AddOrderAsync(db, graph, tomorrow, total: 30_000, afternoon, customerId: graph.CookCustomerId);
        }

        var stats = await StatsAsync(graph);

        var row = Assert.Single(stats, s => s.Date == day);
        Assert.Equal(2, row.Orders);
        Assert.Equal(1, row.UniqueCustomers);
    }

    [Fact]
    public async Task Stats_PublishedMenuWithoutOrders_HasZeroCounts()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        var day = new DateOnly(2026, 6, 25);

        await using (var db = fixture.CreateContext(cookId: null))
        {
            await AddMenuAsync(db, graph, day, MenuStatus.Closed);
        }

        var stats = await StatsAsync(graph);

        var row = Assert.Single(stats, s => s.Date == day);
        Assert.True(row.MenuPublished);
        Assert.Equal((0, 0, 0), (row.Orders, row.Gmv, row.UniqueCustomers));
    }

    [Fact]
    public async Task Stats_DraftScheduledAndCancelledMenusWithoutOrders_ProduceNoRow()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        DateOnly[] days = [new(2026, 6, 26), new(2026, 6, 27), new(2026, 6, 28)];

        await using (var db = fixture.CreateContext(cookId: null))
        {
            await AddMenuAsync(db, graph, days[0], MenuStatus.Draft);
            await AddMenuAsync(db, graph, days[1], MenuStatus.Scheduled);
            await AddMenuAsync(db, graph, days[2], MenuStatus.Cancelled);
        }

        var stats = await StatsAsync(graph);

        Assert.DoesNotContain(stats, s => days.Contains(s.Date));
    }

    /// <summary>Refreshes the view, then reads it as the cook (through the tenant filter).</summary>
    private async Task<List<CookDailyStat>> StatsAsync(CookGraph graph)
    {
        await using var db = fixture.CreateContext(graph.CookId);
        await db.Database.ExecuteSqlRawAsync(CookDailyStatsView.RefreshSql, Ct);
        return await db.CookDailyStats.ToListAsync(Ct);
    }

    private static async Task<long> AddMenuAsync(OshpazimDbContext db, CookGraph graph, DateOnly date, MenuStatus status)
    {
        var menu = new DailyMenu
        {
            CookId = graph.CookId,
            Date = date,
            DeadlineAt = new DateTimeOffset(date.ToDateTime(new TimeOnly(5, 30)), TimeSpan.Zero),
            Status = status,
        };
        db.DailyMenus.Add(menu);
        await db.SaveChangesAsync(Ct);
        return menu.Id;
    }

    /// <summary>Adds an order; without <paramref name="customerId"/> each order gets a new customer.</summary>
    private static async Task AddOrderAsync(
        OshpazimDbContext db,
        CookGraph graph,
        long menuId,
        long total,
        DateTimeOffset createdAt,
        OrderStatus status = OrderStatus.Accepted,
        long? customerId = null)
    {
        if (customerId is null)
        {
            var user = CookGraph.NewUser("Mijoz");
            db.Users.Add(user);
            await db.SaveChangesAsync(Ct);
            var profile = new CookCustomer { CookId = graph.CookId, UserId = user.Id, OfficeId = graph.OfficeId };
            db.CookCustomers.Add(profile);
            await db.SaveChangesAsync(Ct);
            customerId = profile.Id;
        }

        var order = CookGraph.NewOrder(graph.CookId, menuId, customerId.Value, graph.OfficeId, graph.CustomerUserId);
        order.Subtotal = total;
        order.DeliveryFee = 0;
        order.Total = total;
        order.Status = status;
        order.CreatedAt = createdAt;
        db.Orders.Add(order);
        await db.SaveChangesAsync(Ct);
    }
}
