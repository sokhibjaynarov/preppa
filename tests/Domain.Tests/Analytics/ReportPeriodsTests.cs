using Oshpazim.Domain.Analytics;

namespace Oshpazim.Domain.Tests.Analytics;

/// <summary>
/// Step 12 report periods (plan decisions 2, 3, 7): a day, a Monday–Sunday week or a calendar month, all Asia/Tashkent;
/// windows of 14 days, 8 weeks or 12 months, oldest first, the last one holding today.
/// </summary>
public sealed class ReportPeriodsTests
{
    private static DateOnly D(int year, int month, int day) => new(year, month, day);

    [Fact]
    public void BucketOf_Day_IsThatDay()
    {
        Assert.Equal(new ReportRange(D(2026, 12, 5), D(2026, 12, 5)), ReportPeriods.BucketOf(ReportGranularity.Day, D(2026, 12, 5)));
    }

    [Theory]
    [InlineData(2026, 11, 30)] // Monday
    [InlineData(2026, 12, 3)]
    [InlineData(2026, 12, 6)] // Sunday
    public void BucketOf_Week_RunsMondayToSunday(int year, int month, int day)
    {
        Assert.Equal(new ReportRange(D(2026, 11, 30), D(2026, 12, 6)), ReportPeriods.BucketOf(ReportGranularity.Week, D(year, month, day)));
    }

    [Fact]
    public void BucketOf_Week_CrossesTheYear()
    {
        // 1 January 2027 is a Friday: its week starts on Monday 28 December 2026.
        Assert.Equal(new ReportRange(D(2026, 12, 28), D(2027, 1, 3)), ReportPeriods.BucketOf(ReportGranularity.Week, D(2027, 1, 1)));
    }

    [Fact]
    public void BucketOf_Month_IsTheCalendarMonth()
    {
        Assert.Equal(new ReportRange(D(2026, 12, 1), D(2026, 12, 31)), ReportPeriods.BucketOf(ReportGranularity.Month, D(2026, 12, 5)));
        Assert.Equal(new ReportRange(D(2026, 11, 1), D(2026, 11, 30)), ReportPeriods.BucketOf(ReportGranularity.Month, D(2026, 11, 30)));
        Assert.Equal(new ReportRange(D(2028, 2, 1), D(2028, 2, 29)), ReportPeriods.BucketOf(ReportGranularity.Month, D(2028, 2, 10)));
        Assert.Equal(new ReportRange(D(2027, 2, 1), D(2027, 2, 28)), ReportPeriods.BucketOf(ReportGranularity.Month, D(2027, 2, 28)));
    }

    [Theory]
    [InlineData(ReportGranularity.Day, 14)]
    [InlineData(ReportGranularity.Week, 8)]
    [InlineData(ReportGranularity.Month, 12)]
    public void Window_HasFixedBuckets_OldestFirst_EndingWithToday(ReportGranularity granularity, int count)
    {
        var today = D(2026, 12, 5);
        var window = ReportPeriods.Window(granularity, today);

        Assert.Equal(count, window.Count);
        Assert.Equal(ReportPeriods.BucketOf(granularity, today), window[^1]);
        for (var i = 1; i < window.Count; i++)
        {
            Assert.Equal(window[i - 1].End.AddDays(1), window[i].Start);
        }
    }

    [Fact]
    public void Window_Months_CrossTheYear()
    {
        var window = ReportPeriods.Window(ReportGranularity.Month, D(2026, 3, 1));
        Assert.Equal(new ReportRange(D(2025, 4, 1), D(2025, 4, 30)), window[0]);
        Assert.Equal(new ReportRange(D(2026, 2, 1), D(2026, 2, 28)), window[^2]);
    }

    [Fact]
    public void Instants_AreTashkentMidnights_InUtc()
    {
        var (from, to) = ReportPeriods.Instants(new ReportRange(D(2026, 12, 1), D(2026, 12, 7)));

        // 00:00 Tashkent is 19:00 UTC the day before.
        Assert.Equal(new DateTimeOffset(2026, 11, 30, 19, 0, 0, TimeSpan.Zero), from);
        Assert.Equal(new DateTimeOffset(2026, 12, 7, 19, 0, 0, TimeSpan.Zero), to);
    }

    [Fact]
    public void Contains_UsesTheTashkentDay()
    {
        var day = new ReportRange(D(2026, 12, 2), D(2026, 12, 2));

        Assert.False(ReportPeriods.Contains(day, new DateTimeOffset(2026, 12, 1, 18, 59, 59, TimeSpan.Zero)));
        Assert.True(ReportPeriods.Contains(day, new DateTimeOffset(2026, 12, 1, 19, 0, 0, TimeSpan.Zero)));
        Assert.True(ReportPeriods.Contains(day, new DateTimeOffset(2026, 12, 2, 18, 59, 59, TimeSpan.Zero)));
        Assert.False(ReportPeriods.Contains(day, new DateTimeOffset(2026, 12, 2, 19, 0, 0, TimeSpan.Zero)));
    }

    [Theory]
    [InlineData(100_000, 3, 33_333)]
    [InlineData(90_000, 3, 30_000)]
    [InlineData(0, 0, 0)]
    [InlineData(50_000, 0, 0)]
    public void AverageCheck_RoundsDown_AndIsZeroWithoutOrders(long sales, long orders, long expected)
    {
        Assert.Equal(expected, ReportPeriods.AverageCheck(sales, orders));
    }
}
