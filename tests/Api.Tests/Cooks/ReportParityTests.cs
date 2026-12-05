using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Oshpazim.Api.Admin;
using Oshpazim.Api.Tests.Owner;
using Oshpazim.Domain.Menus;
using Oshpazim.Infrastructure.Reports;
using static Oshpazim.Api.Tests.Deadlines.DeadlineWorld;

namespace Oshpazim.Api.Tests.Cooks;

/// <summary>
/// Step 12 acceptance: the cook's report and the admin panel read the same numbers (one source, v_cook_daily_stats),
/// and the breakdowns add up to the sales.
/// </summary>
public sealed class ReportParityTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    [Fact]
    public async Task CookReport_MatchesTheAdminPanel_DayBy7Days_AndBreakdownsAddUp()
    {
        var cook = await StatsSeed.CookAsync(Services);
        var today = StatsSeed.Today;
        await StatsSeed.MenuAsync(Services, cook.CookId, today, MenuStatus.Open,
            new SeedOrder("IT Park", 35_000, "Osh", 1), new SeedOrder("IT Park", 65_000, "Osh", 2),
            new SeedOrder("Uy", 47_000, "Manti", 1, Personal: true), new SeedOrder("Bank", 99_000, Cancelled: true));
        await StatsSeed.MenuAsync(Services, cook.CookId, today.AddDays(-3), MenuStatus.Delivered, new SeedOrder("Bank", 40_000, "Manti", 1));
        await StatsSeed.MenuAsync(Services, cook.CookId, today.AddDays(-6), MenuStatus.Delivered, new SeedOrder("IT Park", 30_000));
        await StatsSeed.MenuAsync(Services, cook.CookId, today.AddDays(-7), MenuStatus.Delivered, new SeedOrder("IT Park", 11_000)); // outside 7 days
        using var client = CookClient(fixture, cook);
        var json = Services.GetRequiredService<IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>>().Value.SerializerOptions;

        var report = (await client.GetFromJsonAsync<CookReport>("/api/cook/reports", json, Ct))!;
        await StatsSeed.RefreshAsync(Services);
        await using var scope = Services.CreateAsyncScope();
        var stats = scope.ServiceProvider.GetRequiredService<PlatformStats>();
        var admin = Assert.Single(await stats.CooksAsync(stats.Now, [cook.CookId], Ct));

        var last7 = report.Buckets.TakeLast(7).ToList();
        Assert.Equal((admin.OrdersToday, admin.GmvToday), (report.Selected.Orders, report.Selected.Sales));
        Assert.Equal((admin.Orders7Days, admin.Gmv7Days), (last7.Sum(day => day.Orders), last7.Sum(day => day.Sales)));
        Assert.Equal((3L, 147_000L), (report.Selected.Orders, report.Selected.Sales));
        Assert.Equal(147_000L + 40_000 + 30_000, last7.Sum(day => day.Sales));

        Assert.Equal(report.Selected.Sales, report.Addresses.Sum(row => row.Total));
        Assert.Equal(report.Selected.Orders, report.Addresses.Sum(row => row.Orders));
        Assert.Equal(report.Selected.Sales, report.Dishes.Sum(dish => dish.Total)); // no delivery or discount in these orders
        Assert.Equal(["Osh", "Manti"], report.Dishes.Select(dish => dish.Name).ToArray());
        Assert.True(report.Addresses[^1].Personal);
    }
}
