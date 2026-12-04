using Oshpazim.Domain.Analytics;
using Oshpazim.Domain.Cooks;

namespace Oshpazim.Domain.Tests;

public sealed class CookMetricsTests
{
    private static readonly int[] Weekdays = [1, 2, 3, 4, 5];

    // Friday 4 December 2026.
    private static readonly DateOnly Friday = new(2026, 12, 4);

    private static readonly CookDay Active = new(MenuPublished: true, Orders: 3, Gmv: 90_000);
    private static readonly CookDay MenuNoOrders = new(MenuPublished: true, Orders: 0, Gmv: 0);
    private static readonly CookDay Empty = default;

    private static Func<DateOnly, CookDay> Days(params (DateOnly Date, CookDay Day)[] days)
    {
        var map = days.ToDictionary(day => day.Date, day => day.Day);
        return date => map.GetValueOrDefault(date);
    }

    [Fact]
    public void ActiveDay_NeedsAPublishedMenuAndAnOrder()
    {
        Assert.True(Active.Active);
        Assert.False(MenuNoOrders.Active);
        Assert.False(new CookDay(MenuPublished: false, Orders: 2, Gmv: 1).Active);
    }

    [Fact]
    public void Streak_SkipsDaysOff_StopsAtTheFirstInactiveWorkDay()
    {
        // Mon 30 Nov inactive; Tue–Fri active; the weekend before is off anyway.
        var days = Days(
            (Friday, Active),
            (Friday.AddDays(-1), Active),
            (Friday.AddDays(-2), Active),
            (Friday.AddDays(-3), Active),
            (Friday.AddDays(-4), MenuNoOrders));

        Assert.Equal(4, CookMetrics.ActiveStreak(days, Weekdays, Friday, todayCounts: true, since: Friday.AddDays(-30)));
    }

    [Fact]
    public void Streak_BeforeTodaysDeadline_CountsFromYesterday()
    {
        var days = Days((Friday, Empty), (Friday.AddDays(-1), Active), (Friday.AddDays(-2), Active));

        Assert.Equal(2, CookMetrics.ActiveStreak(days, Weekdays, Friday, todayCounts: false, since: Friday.AddDays(-30)));
        Assert.Equal(0, CookMetrics.ActiveStreak(days, Weekdays, Friday, todayCounts: true, since: Friday.AddDays(-30)));
    }

    [Fact]
    public void Streak_AcrossAWeekend()
    {
        var monday = new DateOnly(2026, 12, 7);
        var days = Days((monday, Active), (Friday, Active), (Friday.AddDays(-1), Empty));

        Assert.Equal(2, CookMetrics.ActiveStreak(days, Weekdays, monday, todayCounts: true, since: monday.AddDays(-30)));
    }

    [Fact]
    public void MissedMenuDays_CountsWorkDaysWithoutMenu_NotBeforeRegistration()
    {
        var days = Days((Friday.AddDays(-2), MenuNoOrders));

        Assert.Equal(2, CookMetrics.MissedMenuDays(days, Weekdays, Friday, todayCounts: true, since: Friday.AddDays(-30)));
        Assert.Equal(1, CookMetrics.MissedMenuDays(days, Weekdays, Friday, todayCounts: false, since: Friday.AddDays(-30)));

        // Registered yesterday: only yesterday and today can be missed.
        Assert.Equal(2, CookMetrics.MissedMenuDays(Days(), Weekdays, Friday, todayCounts: true, since: Friday.AddDays(-1)));
    }

    [Fact]
    public void MissedMenuDays_AWeekendIsNotMissed()
    {
        var sunday = new DateOnly(2026, 12, 6);

        Assert.Equal(0, CookMetrics.MissedMenuDays(Days((Friday, Active)), Weekdays, sunday, todayCounts: true, since: sunday.AddDays(-30)));
    }

    [Fact]
    public void WeeklyActive_ThreeActiveWorkDaysOfTheLastSeven()
    {
        var two = Days((Friday, Active), (Friday.AddDays(-1), Active));
        var three = Days((Friday, Active), (Friday.AddDays(-1), Active), (Friday.AddDays(-4), Active));
        var tooOld = Days((Friday, Active), (Friday.AddDays(-1), Active), (Friday.AddDays(-7), Active));

        Assert.False(CookMetrics.WeeklyActive(two, Weekdays, Friday));
        Assert.True(CookMetrics.WeeklyActive(three, Weekdays, Friday));
        Assert.False(CookMetrics.WeeklyActive(tooOld, Weekdays, Friday));
    }

    [Fact]
    public void WeeklyActive_ADayOffDoesNotCount()
    {
        var saturday = new DateOnly(2026, 12, 5);
        var days = Days((saturday, Active), (Friday, Active), (Friday.AddDays(-1), Active));

        Assert.False(CookMetrics.WeeklyActive(days, Weekdays, saturday));
        Assert.True(CookMetrics.WeeklyActive(days, [1, 2, 3, 4, 5, 6], saturday));
    }

    [Fact]
    public void TodayCounts_AfterTheMenuDeadline_OrTheDefaultDeadline()
    {
        var deadline = TashkentTime.At(Friday, new TimeOnly(10, 30));

        Assert.False(CookMetrics.TodayCounts(deadline.AddSeconds(-1), deadline, defaultDeadline: null));
        Assert.True(CookMetrics.TodayCounts(deadline, deadline, defaultDeadline: null));
        Assert.False(CookMetrics.TodayCounts(TashkentTime.At(Friday, new TimeOnly(11, 59)), null, defaultDeadline: null));
        Assert.True(CookMetrics.TodayCounts(TashkentTime.At(Friday, new TimeOnly(12, 0)), null, defaultDeadline: null));
        Assert.True(CookMetrics.TodayCounts(TashkentTime.At(Friday, new TimeOnly(10, 0)), null, new TimeOnly(9, 30)));
    }

    [Fact]
    public void ChurnRisk_TrialOrActiveWithTwoMissedDays()
    {
        Assert.True(CookMetrics.ChurnRisk(CookStatus.Trial, 2));
        Assert.True(CookMetrics.ChurnRisk(CookStatus.Active, 5));
        Assert.False(CookMetrics.ChurnRisk(CookStatus.Active, 1));
        Assert.False(CookMetrics.ChurnRisk(CookStatus.Suspended, 5));
        Assert.False(CookMetrics.ChurnRisk(CookStatus.PastDue, 5));
    }

    [Fact]
    public void Mrr_ActiveAndPastDueOnly()
    {
        var mrr = CookMetrics.Mrr(
        [
            new MrrInput(CookStatus.Active, 99_000, 500, 100),
            new MrrInput(CookStatus.PastDue, 99_000, 0, 10),
            new MrrInput(CookStatus.Trial, 99_000, 500, 100),
            new MrrInput(CookStatus.Churned, 99_000, 500, 100),
        ]);

        Assert.Equal(99_000 + 50_000 + 99_000, mrr);
    }

    [Fact]
    public void AverageCheck_RoundsDown_ZeroWithoutOrders()
    {
        Assert.Equal(33_333, CookMetrics.AverageCheck(100_000, 3));
        Assert.Equal(0, CookMetrics.AverageCheck(0, 0));
    }

    [Fact]
    public void TrialDaysLeft_InTashkentDays()
    {
        var now = TashkentTime.At(Friday, new TimeOnly(23, 0));

        Assert.Equal(3, CookMetrics.TrialDaysLeft(TashkentTime.At(Friday.AddDays(3), new TimeOnly(1, 0)), now));
        Assert.Equal(0, CookMetrics.TrialDaysLeft(TashkentTime.At(Friday, new TimeOnly(23, 30)), now));
    }
}
