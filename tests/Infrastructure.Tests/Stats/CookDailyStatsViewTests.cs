using Microsoft.EntityFrameworkCore;
using Npgsql;
using Preppa.Domain.Analytics;
using Preppa.Domain.Cooks;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Persistence.Views;
using Preppa.Infrastructure.Tests.Tenancy;

namespace Preppa.Infrastructure.Tests.Stats;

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
    public async Task Stats_CountOrdersOnTheirMenuDate_WhenEverTheyWerePlaced()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        var day = new DateOnly(2026, 7, 15);

        await using (var db = fixture.CreateContext(cookId: null))
        {
            var menuId = await AddMenuAsync(db, graph, day, MenuStatus.Closed);

            // 20:00 in Tashkent the evening before (14 July, 15:00 UTC).
            await AddOrderAsync(db, graph, menuId, total: 30_000, new DateTimeOffset(2026, 7, 14, 15, 0, 0, TimeSpan.Zero));

            // 23:30 and 00:30 in Tashkent around midnight before the menu day (18:30 and 19:30 UTC on 14 July).
            await AddOrderAsync(db, graph, menuId, total: 40_000, new DateTimeOffset(2026, 7, 14, 18, 30, 0, TimeSpan.Zero));
            await AddOrderAsync(db, graph, menuId, total: 50_000, new DateTimeOffset(2026, 7, 14, 19, 30, 0, TimeSpan.Zero));
        }

        var stats = await StatsAsync(graph);

        var row = Assert.Single(stats, s => s.Date == day);
        Assert.True(row.MenuPublished);
        Assert.Equal((3, 120_000), (row.Orders, row.Gmv));
        Assert.DoesNotContain(stats, s => s.Date == day.AddDays(-1));
    }

    [Fact]
    public async Task Stats_UniqueCustomers_CountsDistinctCustomersPerDay()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        var day = new DateOnly(2026, 6, 20);
        var afternoon = new DateTimeOffset(2026, 6, 20, 10, 0, 0, TimeSpan.Zero); // 15:00 in Tashkent

        await using (var db = fixture.CreateContext(cookId: null))
        {
            // A cook has one menu per day. One customer cancels and orders again; another customer orders once.
            var lunch = await AddMenuAsync(db, graph, day, MenuStatus.Open);
            await AddOrderAsync(db, graph, lunch, total: 30_000, afternoon, OrderStatus.Cancelled, customerId: graph.CookCustomerId);
            await AddOrderAsync(db, graph, lunch, total: 30_000, afternoon, customerId: graph.CookCustomerId);
            await AddOrderAsync(db, graph, lunch, total: 30_000, afternoon);
        }

        var stats = await StatsAsync(graph);

        var row = Assert.Single(stats, s => s.Date == day);
        Assert.Equal(2, row.Orders);
        Assert.Equal(2, row.UniqueCustomers);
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

    /// <summary>The API's connections cancel a statement after a minute (deploy/prod/docker-compose.yml), here after 200 ms.</summary>
    [Fact]
    public async Task Refresh_HasATimeLimitOfItsOwn_NotTheConnections()
    {
        var limited = new NpgsqlConnectionStringBuilder(fixture.ConnectionString) { Options = "-c statement_timeout=200", MaxPoolSize = 2 };
        var options = new DbContextOptionsBuilder<PreppaDbContext>().UseNpgsql(limited.ConnectionString).UseSnakeCaseNamingConvention().Options;
        await using var db = new PreppaDbContext(options, new CookTenant());
        await using var other = fixture.CreateContext(cookId: null);
        await using var running = await other.Database.BeginTransactionAsync(Ct);
        await other.Database.ExecuteSqlRawAsync(CookDailyStatsView.RefreshSql, Ct);

        // It waits for the refresh that is already running, longer than the connection allows a statement.
        var refresh = CookDailyStatsView.RefreshAsync(db, Ct);
        await Task.Delay(600, Ct);
        await running.CommitAsync(Ct);
        await refresh;

        // The connection goes back to the pool with its own limit.
        var cancelled = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync("SELECT pg_sleep(1)", Ct));
        Assert.Equal(PostgresErrorCodes.QueryCanceled, cancelled.SqlState);
    }

    /// <summary>Refreshes the view, then reads it as the cook (through the tenant filter).</summary>
    private async Task<List<CookDailyStat>> StatsAsync(CookGraph graph)
    {
        await using var db = fixture.CreateContext(graph.CookId);
        await db.Database.ExecuteSqlRawAsync(CookDailyStatsView.RefreshSql, Ct);
        return await db.CookDailyStats.ToListAsync(Ct);
    }

    private static async Task<long> AddMenuAsync(PreppaDbContext db, CookGraph graph, DateOnly date, MenuStatus status)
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
        PreppaDbContext db,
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
            var profile = new CookCustomer { CookId = graph.CookId, UserId = user.Id, DefaultAddressId = graph.AddressId };
            db.CookCustomers.Add(profile);
            await db.SaveChangesAsync(Ct);
            customerId = profile.Id;
        }

        var order = CookGraph.NewOrder(graph.CookId, menuId, customerId.Value, graph.AddressId, graph.CustomerUserId);
        order.Subtotal = total;
        order.DeliveryFee = 0;
        order.Total = total;
        order.Status = status;
        order.CreatedAt = createdAt;
        db.Orders.Add(order);
        await db.SaveChangesAsync(Ct);
    }
}
