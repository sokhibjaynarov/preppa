using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Oshpazim.Api.Auth;
using Oshpazim.Api.Cooks;
using Oshpazim.Api.Tests.Customers;
using Oshpazim.Domain;
using Oshpazim.Domain.Analytics;
using Oshpazim.Infrastructure.Reports;
using static Oshpazim.Api.Tests.Deadlines.DeadlineWorld;

namespace Oshpazim.Api.Tests.Cooks;

/// <summary>
/// Step 12 "Hisobotlar" (SPEC "Oshpaz paneli" 9): <c>GET /api/cook/reports</c> — sales, money, dishes, addresses and
/// unpaid debt of the cook, by day, week or month, with a selectable period.
/// </summary>
public sealed class ReportEndpointsTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    private static DateOnly Today => TashkentTime.Today(DateTimeOffset.UtcNow);

    private async Task<CookReport> GetAsync(HttpClient client, string path)
    {
        var json = Services.GetRequiredService<IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>>().Value.SerializerOptions;
        using var response = await client.GetAsync(path, Ct);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<CookReport>(json, Ct))!;
    }

    [Fact]
    public async Task Day_TodaysSalesMoneyDishesAddressesAndUnpaid_ReadFresh()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var (dilnoza, _) = await OrderAsync(fixture, world, "Dilnoza");
        await OrderAsync(fixture, world, "Anvar", lines: [(world.PlovItemId, 2)]);
        await CloseMenuAsync(Services, world);
        using var cook = CookClient(fixture, world.Cook);
        using var paid = await cook.PostAsJsonAsync(
            $"/api/cook/customers/{dilnoza.ProfileId}/payments", new { clientRequestId = Guid.NewGuid(), amount = 20_000, method = "cash" }, Ct);
        paid.EnsureSuccessStatusCode();

        var report = await GetAsync(cook, "/api/cook/reports");

        Assert.Equal((ReportGranularity.Day, Today), (report.Granularity, report.Today));
        Assert.Equal(ReportPeriods.DayBuckets, report.Buckets.Count);
        Assert.Equal(report.Buckets[^1], report.Selected);
        Assert.Equal((Today, Today), (report.Selected.Start, report.Selected.End));
        Assert.Equal((2L, 100_000L, 20_000L, 0L, 20_000L), (report.Selected.Orders, report.Selected.Sales, report.Selected.Received, report.Selected.Refunded, report.Selected.Net));
        Assert.Equal(50_000, report.AverageCheck);
        var plov = Assert.Single(report.Dishes);
        Assert.Equal((3L, 90_000L), (plov.Qty, plov.Total));
        var address = Assert.Single(report.Addresses);
        Assert.Equal((world.AddressId, 2L, 100_000L), (address.AddressId, address.Orders, address.Total));
        Assert.Equal(new ReportUnpaid(80_000, 80_000, 0, 2), report.Unpaid);
    }

    [Fact]
    public async Task WeekAndMonth_AndAnOlderPeriodByAnchor()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        await OrderAsync(fixture, world, "Dilnoza");
        using var cook = CookClient(fixture, world.Cook);

        var week = await GetAsync(cook, "/api/cook/reports?granularity=week");
        Assert.Equal(ReportPeriods.WeekBuckets, week.Buckets.Count);
        Assert.Equal(ReportPeriods.BucketOf(ReportGranularity.Week, Today), new ReportRange(week.Selected.Start, week.Selected.End));
        Assert.Equal(35_000, week.Selected.Sales);

        var month = await GetAsync(cook, "/api/cook/reports?granularity=month");
        Assert.Equal(ReportPeriods.MonthBuckets, month.Buckets.Count);
        Assert.Equal(35_000, month.Selected.Sales);

        var older = Today.AddDays(-7);
        var lastWeek = await GetAsync(cook, $"/api/cook/reports?granularity=week&anchor={older:yyyy-MM-dd}");
        Assert.Equal(ReportPeriods.BucketOf(ReportGranularity.Week, older).Start, lastWeek.Selected.Start);
        Assert.Equal((0L, 0L), (lastWeek.Selected.Sales, lastWeek.AverageCheck));
        Assert.Empty(lastWeek.Dishes);
        Assert.Empty(lastWeek.Addresses);
        Assert.Equal(35_000, lastWeek.Buckets[^1].Sales); // the chart still has every period

        // An anchor after today shows today's period.
        var future = await GetAsync(cook, $"/api/cook/reports?anchor={Today.AddDays(3):yyyy-MM-dd}");
        Assert.Equal(Today, future.Selected.Start);
    }

    [Theory]
    [InlineData("granularity=year")]
    [InlineData("granularity=")]
    [InlineData("anchor=05.12.2026")]
    [InlineData("anchor=2026-13-01")]
    [InlineData("granularity=day&anchor=2020-01-01")] // before the 14-day window
    public async Task BadQuery_Is400(string query)
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        using var cook = CookClient(fixture, world.Cook);

        using var response = await cook.GetAsync($"/api/cook/reports?{query}", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("day", 13, 14)]
    [InlineData("week", 7 * 7, 8 * 7)]
    public async Task Anchor_TheOldestPeriodIsIn_TheOneBeforeIsNot(string granularity, int oldestDaysAgo, int outsideDaysAgo)
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        using var cook = CookClient(fixture, world.Cook);
        var g = granularity == "day" ? ReportGranularity.Day : ReportGranularity.Week;
        var oldest = ReportPeriods.Window(g, Today)[0];
        var inside = ReportPeriods.BucketOf(g, Today.AddDays(-oldestDaysAgo));
        var outside = ReportPeriods.BucketOf(g, Today.AddDays(-outsideDaysAgo));

        var report = await GetAsync(cook, $"/api/cook/reports?granularity={granularity}&anchor={inside.Start:yyyy-MM-dd}");
        using var refused = await cook.GetAsync($"/api/cook/reports?granularity={granularity}&anchor={outside.End:yyyy-MM-dd}", Ct);

        Assert.Equal(oldest.Start, inside.Start);
        Assert.Equal(oldest.Start, report.Selected.Start);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
    }

    [Fact]
    public async Task CookRoleOnly()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var customer = await CustomerApi.CustomerAsync(Services, world, firstName: "Dilnoza");
        using var asCustomer = fixture.CreateClient(customer.Token);
        using var anonymous = fixture.CreateClient();

        using var forbidden = await asCustomer.GetAsync("/api/cook/reports", Ct);
        using var unauthorized = await anonymous.GetAsync("/api/cook/reports", Ct);

        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
    }

    [Fact]
    public async Task Refresh_AtMostOncePerInterval_ZeroAlways()
    {
        var clock = new ManualTimeProvider(DateTimeOffset.UtcNow);
        var throttled = new ReportViewRefresher(Options.Create(new ReportOptions { RefreshInterval = TimeSpan.FromSeconds(30) }), clock);
        var runs = 0;
        Task Refresh(CancellationToken _)
        {
            runs++;
            return Task.CompletedTask;
        }

        Assert.True(await throttled.RefreshIfStaleAsync(Refresh, Ct));
        clock.UtcNow = clock.UtcNow.AddSeconds(29);
        Assert.False(await throttled.RefreshIfStaleAsync(Refresh, Ct));
        clock.UtcNow = clock.UtcNow.AddSeconds(1);
        Assert.True(await throttled.RefreshIfStaleAsync(Refresh, Ct));
        Assert.Equal(2, runs);

        var always = new ReportViewRefresher(Options.Create(new ReportOptions { RefreshInterval = TimeSpan.Zero }), clock);
        Assert.True(await always.RefreshIfStaleAsync(Refresh, Ct));
        Assert.True(await always.RefreshIfStaleAsync(Refresh, Ct));
        Assert.Equal(4, runs);
        Assert.Equal(TimeSpan.FromSeconds(30), new ReportOptions().RefreshInterval);
    }

    [Fact]
    public async Task Refresh_AFailedRefreshIsRetriedNextTime()
    {
        var clock = new ManualTimeProvider(DateTimeOffset.UtcNow);
        var refresher = new ReportViewRefresher(Options.Create(new ReportOptions()), clock);

        await Assert.ThrowsAsync<InvalidOperationException>(() => refresher.RefreshIfStaleAsync(_ => throw new InvalidOperationException(), Ct));
        Assert.True(await refresher.RefreshIfStaleAsync(_ => Task.CompletedTask, Ct));
    }
}
