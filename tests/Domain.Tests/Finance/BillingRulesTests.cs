using Preppa.Domain.Cooks;
using Preppa.Domain.Finance;
using Preppa.Domain.Platform;

namespace Preppa.Domain.Tests.Finance;

/// <summary>
/// Step 11 billing rules (SPEC "Super-admin panel" 5, "Oshpaz holatlari", "Background job'lar"; plan decisions 2–8,
/// 12–14): the billed period is the previous Asia/Tashkent calendar month; amount = monthly + per-order × orders.
/// </summary>
public sealed class BillingRulesTests
{
    private static DateTimeOffset Tashkent(int year, int month, int day, int hour = 12, int minute = 0) =>
        new(year, month, day, hour, minute, 0, TimeSpan.FromHours(5));

    [Fact]
    public void Previous_IsTheLastTashkentCalendarMonth()
    {
        Assert.Equal(new BillingPeriod(new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 1)), BillingPeriod.Previous(Tashkent(2026, 12, 1, 3)));
        Assert.Equal(new BillingPeriod(new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 1)), BillingPeriod.Previous(Tashkent(2026, 12, 31, 23, 59)));
        Assert.Equal(new BillingPeriod(new DateOnly(2026, 12, 1), new DateOnly(2027, 1, 1)), BillingPeriod.Previous(Tashkent(2027, 1, 1, 0, 0)));
        Assert.Equal(new BillingPeriod(new DateOnly(2028, 2, 1), new DateOnly(2028, 3, 1)), BillingPeriod.Previous(Tashkent(2028, 3, 15)));
    }

    [Fact]
    public void Previous_UsesTashkentNotUtc_AtTheMonthBoundary()
    {
        // 2026-12-31 19:00 UTC is already 2027-01-01 00:00 in Tashkent: December is the previous month.
        var newYear = new DateTimeOffset(2026, 12, 31, 19, 0, 0, TimeSpan.Zero);
        Assert.Equal(new DateOnly(2026, 12, 1), BillingPeriod.Previous(newYear).Start);

        // One minute earlier it is still December in Tashkent: November.
        Assert.Equal(new DateOnly(2026, 11, 1), BillingPeriod.Previous(newYear.AddMinutes(-1)).Start);
    }

    [Fact]
    public void Period_LastDayAndKey()
    {
        var period = new BillingPeriod(new DateOnly(2028, 2, 1), new DateOnly(2028, 3, 1));
        Assert.Equal(new DateOnly(2028, 2, 29), period.LastDay);
        Assert.Equal("2028-02", period.Key);
    }

    [Theory]
    [InlineData(100_000, 1_000, 0, 100_000)]
    [InlineData(100_000, 1_000, 37, 137_000)]
    [InlineData(0, 2_000, 10, 20_000)]
    [InlineData(0, 0, 50, 0)]
    public void Amount_IsMonthlyPlusPerOrderTimesOrders(long monthly, long perOrder, long orders, long expected) =>
        Assert.Equal(expected, InvoiceAmount.Of(monthly, perOrder, orders));

    [Fact]
    public void Amount_RefusesNegativeInputAndOverflow()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => InvoiceAmount.Of(-1, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => InvoiceAmount.Of(0, -1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => InvoiceAmount.Of(0, 0, -1));
        Assert.Throws<OverflowException>(() => InvoiceAmount.Of(long.MaxValue, 1, 1));
        Assert.Throws<OverflowException>(() => InvoiceAmount.Of(0, long.MaxValue, 2));
    }

    private static readonly BillingPeriod November = new(new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 1));
    private static readonly DateTimeOffset LongAgo = Tashkent(2026, 1, 1);

    [Theory]
    [InlineData(CookStatus.Trial, true)]
    [InlineData(CookStatus.Active, true)]
    [InlineData(CookStatus.PastDue, true)]
    [InlineData(CookStatus.Suspended, false)]
    [InlineData(CookStatus.Churned, false)]
    public void Billable_OnlyWorkingStatusesWithAPlan(CookStatus status, bool expected)
    {
        Assert.Equal(expected, BillingRules.IsBillable(status, planId: 1, trialEndsAt: Tashkent(2026, 10, 1), LongAgo, November));
        Assert.False(BillingRules.IsBillable(status, planId: null, trialEndsAt: Tashkent(2026, 10, 1), LongAgo, November));
    }

    [Fact]
    public void Billable_OnlyWhenTheTrialEndedBeforeTheMonthBegan()
    {
        // Trial over on 31 October (Tashkent): November is a full paid month.
        Assert.True(BillingRules.IsBillable(CookStatus.Active, 1, Tashkent(2026, 10, 31, 23, 59), LongAgo, November));

        // Trial over on 1 November or later: November is (partly) trial, free; no proration (decision 4).
        Assert.False(BillingRules.IsBillable(CookStatus.Active, 1, Tashkent(2026, 11, 1, 0, 0), LongAgo, November));
        Assert.False(BillingRules.IsBillable(CookStatus.Trial, 1, Tashkent(2026, 11, 20), LongAgo, November));

        // 31 October 19:30 UTC is 1 November in Tashkent.
        Assert.False(BillingRules.IsBillable(CookStatus.Active, 1, new DateTimeOffset(2026, 10, 31, 19, 30, 0, TimeSpan.Zero), LongAgo, November));

        // No trial date: the cook must have existed before the month.
        Assert.True(BillingRules.IsBillable(CookStatus.Active, 1, null, Tashkent(2026, 10, 31), November));
        Assert.False(BillingRules.IsBillable(CookStatus.Active, 1, null, Tashkent(2026, 11, 2), November));
    }

    [Fact]
    public void PastDue_SevenDaysAfterTheDueTime()
    {
        var due = Tashkent(2026, 12, 8, 3);
        Assert.False(BillingRules.IsPastDue(due, due.AddDays(7).AddSeconds(-1)));
        Assert.True(BillingRules.IsPastDue(due, due.AddDays(7)));
    }

    [Fact]
    public void Overdue_AlertKey_FirstOnTheDueDay_ThenWeekly()
    {
        var due = Tashkent(2026, 12, 8, 3);
        Assert.Null(BillingRules.OverdueAlertKey(5, due, due.AddSeconds(-1)));
        Assert.Equal("invoice-overdue:5:0", BillingRules.OverdueAlertKey(5, due, due));
        Assert.Equal("invoice-overdue:5:0", BillingRules.OverdueAlertKey(5, due, due.AddDays(6.9)));
        Assert.Equal("invoice-overdue:5:1", BillingRules.OverdueAlertKey(5, due, due.AddDays(7)));
        Assert.Equal("invoice-overdue:5:3", BillingRules.OverdueAlertKey(5, due, due.AddDays(21.5)));
    }

    [Fact]
    public void LastActivity_IsTheLatestOfActiveMenuAndSignUp()
    {
        var created = Tashkent(2026, 1, 1);
        Assert.Equal(created, BillingRules.LastActivity(null, null, created));
        Assert.Equal(Tashkent(2026, 3, 1), BillingRules.LastActivity(Tashkent(2026, 3, 1), Tashkent(2026, 2, 1), created));
        Assert.Equal(Tashkent(2026, 4, 1), BillingRules.LastActivity(Tashkent(2026, 3, 1), Tashkent(2026, 4, 1), created));
    }

    [Fact]
    public void Churned_After30DaysWithoutActivity()
    {
        var last = Tashkent(2026, 11, 1);
        Assert.False(BillingRules.IsChurned(last, null, last.AddDays(30).AddSeconds(-1)));
        Assert.True(BillingRules.IsChurned(last, null, last.AddDays(30)));
    }

    [Fact]
    public void Churned_ACookBroughtBackByAnOwner_HasTheirThirtyDaysFromThen()
    {
        var last = Tashkent(2026, 9, 1);
        var back = Tashkent(2026, 11, 1);
        Assert.False(BillingRules.IsChurned(last, back, back.AddDays(30).AddSeconds(-1)));
        Assert.True(BillingRules.IsChurned(last, back, back.AddDays(30)));

        // Active since then: from the activity.
        Assert.False(BillingRules.IsChurned(back.AddDays(5), back, back.AddDays(34)));
    }

    [Theory]
    [InlineData(4, false)]
    [InlineData(3, true)]
    [InlineData(1, true)]
    [InlineData(0, true)]
    [InlineData(-1, false)]
    public void TrialReminder_ThreeDaysOrLessLeft(int daysLeft, bool expected)
    {
        var now = Tashkent(2026, 12, 5, 9);
        Assert.Equal(expected, BillingRules.TrialEndingSoon(now.AddDays(daysLeft), now));
    }

    [Fact]
    public void Keys_TrialByItsEndDate_ReminderByTashkentDay()
    {
        Assert.Equal("trial-ending:7:2026-12-08", BillingRules.TrialEndingKey(7, Tashkent(2026, 12, 8, 1)));
        Assert.Equal("trial-ended:7:2026-12-08", BillingRules.TrialEndedKey(7, Tashkent(2026, 12, 8, 1)));
        Assert.Equal("invoice-remind:9:2026-12-06", BillingRules.ReminderKey(9, new DateTimeOffset(2026, 12, 5, 19, 0, 0, TimeSpan.Zero)));
    }

    [Fact]
    public void DueAt_IsTheEndOfTheTashkentDay_TermDaysAfterGeneration()
    {
        var at = Tashkent(2026, 12, 1, 3);
        var due = BillingRules.DueAt(at, BillingRules.DefaultDueDays);
        Assert.Equal(Tashkent(2026, 12, 8, 23).AddMinutes(59).AddSeconds(59), due);
        Assert.Equal(new DateOnly(2026, 12, 8), TashkentTime.Today(due));
        Assert.False(BillingRules.IsOverdue(due, Tashkent(2026, 12, 8, 23).AddMinutes(59)));
        Assert.True(BillingRules.IsOverdue(due, Tashkent(2026, 12, 9, 0)));
        Assert.Equal(7, BillingRules.DefaultDueDays);
    }

    [Theory]
    [InlineData("Start", 100_000, 1_000, 14, true)]
    [InlineData("S", 0, 0, 0, true)]
    [InlineData("", 1, 1, 1, false)]
    [InlineData("   ", 1, 1, 1, false)]
    [InlineData("Start", -1, 0, 14, false)]
    [InlineData("Start", 10_000_001, 0, 14, false)]
    [InlineData("Start", 10_000_000, 100_000, 90, true)]
    [InlineData("Start", 0, 100_001, 14, false)]
    [InlineData("Start", 0, -1, 14, false)]
    [InlineData("Start", 0, 0, 91, false)]
    [InlineData("Start", 0, 0, -1, false)]
    public void PlanRules_GuardAgainstTypos(string name, long monthly, long perOrder, int trialDays, bool valid) =>
        Assert.Equal(valid, PlanRules.Validate(name, monthly, perOrder, trialDays).Count == 0);

    [Fact]
    public void PlanRules_NameAtMost64()
    {
        Assert.Empty(PlanRules.Validate(new string('a', 64), 0, 0, 0));
        Assert.Contains("name", PlanRules.Validate(new string('a', 65), 0, 0, 0).Keys);
    }
}
