using Oshpazim.Domain.Analytics;
using Oshpazim.Infrastructure.Orders;
using Oshpazim.Infrastructure.Tests.Orders;

namespace Oshpazim.Infrastructure.Tests.Reports;

/// <summary>
/// Step 12, plan Task 2: "Sotuv" comes from v_cook_daily_stats (the admin dashboard's view): not-cancelled order totals
/// on their menu's date; a week or a month is the sum of its days; empty days are zero; another cook's orders never count.
/// </summary>
public sealed class CookReportsSalesTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly DateOnly Monday = new(2026, 11, 30);

    [Fact]
    public async Task Days_AreTheViewsDays_CancelledOrdersLeftOut_EmptyDaysZero()
    {
        var clock = new TestClock(OrderSeed.Now);
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, customers: 3);
        var monday = await ReportSeed.MenuAsync(fixture, seed, clock, Monday, Ct);
        await ReportSeed.OrderAsync(fixture, seed, clock, monday.MenuId, seed.Customers[0], Ct, plov: 1, itemPlov: monday.PlovItemId);
        await ReportSeed.OrderAsync(fixture, seed, clock, monday.MenuId, seed.Customers[1], Ct, plov: 2, salad: 1, itemPlov: monday.PlovItemId, itemSalad: monday.SaladItemId);
        var cancelled = await ReportSeed.OrderAsync(fixture, seed, clock, monday.MenuId, seed.Customers[2], Ct, plov: 3, itemPlov: monday.PlovItemId);
        await using (var db = fixture.CreateContext(seed.CookId))
        {
            Assert.Null((await new OrderService(db, clock).CancelAsync(cancelled.Id, Ct)).Error);
        }

        var wednesday = await ReportSeed.MenuAsync(fixture, seed, clock, Monday.AddDays(2), Ct);
        await ReportSeed.OrderAsync(fixture, seed, clock, wednesday.MenuId, seed.Customers[0], Ct, plov: 1, itemPlov: wednesday.PlovItemId);

        var report = await ReportSeed.ReportAsync(fixture, seed.CookId, ReportGranularity.Day, Monday.AddDays(6), Ct);

        Assert.Equal(ReportPeriods.DayBuckets, report.Buckets.Count);
        var mondayRow = Assert.Single(report.Buckets, bucket => bucket.Start == Monday);
        Assert.Equal(await ReportSeed.OrdersAsync(fixture, seed.CookId, Monday, Monday, Ct), (mondayRow.Orders, mondayRow.Sales));
        Assert.Equal(2, mondayRow.Orders);
        var tuesday = Assert.Single(report.Buckets, bucket => bucket.Start == Monday.AddDays(1));
        Assert.Equal((0, 0), (tuesday.Orders, tuesday.Sales));
        var wednesdayRow = Assert.Single(report.Buckets, bucket => bucket.Start == Monday.AddDays(2));
        Assert.Equal(1, wednesdayRow.Orders);
    }

    [Fact]
    public async Task OrdersCountOnTheirMenuDate_EvenWhenPlacedTheDayBefore()
    {
        var clock = new TestClock(OrderSeed.Now);
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, customers: 1);
        var menu = await DebtSeed.AddMenuAsync(fixture, seed, Monday, Ct);
        clock.Now = menu.DeadlineAt.AddHours(-20); // Sunday evening in Tashkent
        await ReportSeed.OrderAsync(fixture, seed, clock, menu.MenuId, seed.Customers[0], Ct, plov: 1, itemPlov: menu.PlovItemId);

        var report = await ReportSeed.ReportAsync(fixture, seed.CookId, ReportGranularity.Day, Monday, Ct);

        Assert.Equal(1, report.Buckets[^1].Orders);
        Assert.Equal(0, report.Buckets[^2].Orders);
    }

    [Fact]
    public async Task WeeksAndMonths_AreSumsOfTheirDays()
    {
        var clock = new TestClock(OrderSeed.Now);
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, customers: 1);
        // Sunday 29 November (last week, November), Monday 30 November (this week, November), Tuesday 1 December.
        foreach (var date in new[] { Monday.AddDays(-1), Monday, Monday.AddDays(1) })
        {
            var menu = await ReportSeed.MenuAsync(fixture, seed, clock, date, Ct);
            await ReportSeed.OrderAsync(fixture, seed, clock, menu.MenuId, seed.Customers[0], Ct, plov: 1, itemPlov: menu.PlovItemId);
        }

        var today = Monday.AddDays(4);
        var weeks = await ReportSeed.ReportAsync(fixture, seed.CookId, ReportGranularity.Week, today, Ct);
        Assert.Equal(ReportPeriods.WeekBuckets, weeks.Buckets.Count);
        Assert.Equal(await ReportSeed.OrdersAsync(fixture, seed.CookId, Monday, Monday.AddDays(6), Ct), (weeks.Buckets[^1].Orders, weeks.Buckets[^1].Sales));
        Assert.Equal(2, weeks.Buckets[^1].Orders);
        Assert.Equal(1, weeks.Buckets[^2].Orders);
        Assert.Equal(weeks.Buckets[^1], weeks.Selected);

        var months = await ReportSeed.ReportAsync(fixture, seed.CookId, ReportGranularity.Month, today, Ct);
        Assert.Equal(ReportPeriods.MonthBuckets, months.Buckets.Count);
        Assert.Equal(1, months.Buckets[^1].Orders);
        Assert.Equal(2, months.Buckets[^2].Orders);
        Assert.Equal(await ReportSeed.OrdersAsync(fixture, seed.CookId, new(2026, 11, 1), new(2026, 11, 30), Ct), (months.Buckets[^2].Orders, months.Buckets[^2].Sales));
    }

    [Fact]
    public async Task AnotherCooksOrders_NeverCount()
    {
        var clock = new TestClock(OrderSeed.Now);
        var mine = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, customers: 1);
        var other = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, customers: 1);
        var menu = await ReportSeed.MenuAsync(fixture, other, clock, Monday, Ct);
        await ReportSeed.OrderAsync(fixture, other, clock, menu.MenuId, other.Customers[0], Ct, plov: 2, itemPlov: menu.PlovItemId);

        var report = await ReportSeed.ReportAsync(fixture, mine.CookId, ReportGranularity.Day, Monday, Ct);

        Assert.All(report.Buckets, bucket => Assert.Equal((0, 0), (bucket.Orders, bucket.Sales)));
        Assert.Empty(report.Dishes);
        Assert.Empty(report.Addresses);
    }

    [Fact]
    public async Task AverageCheck_IsTheSelectedPeriodsSalesOverOrders()
    {
        var clock = new TestClock(OrderSeed.Now);
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, customers: 2);
        var menu = await ReportSeed.MenuAsync(fixture, seed, clock, Monday, Ct);
        await ReportSeed.OrderAsync(fixture, seed, clock, menu.MenuId, seed.Customers[0], Ct, plov: 1, itemPlov: menu.PlovItemId);
        await ReportSeed.OrderAsync(fixture, seed, clock, menu.MenuId, seed.Customers[1], Ct, plov: 2, itemPlov: menu.PlovItemId);

        var report = await ReportSeed.ReportAsync(fixture, seed.CookId, ReportGranularity.Day, Monday, Ct);

        Assert.Equal(ReportPeriods.AverageCheck(report.Selected.Sales, report.Selected.Orders), report.AverageCheck);
        Assert.True(report.AverageCheck > 0);
    }
}
