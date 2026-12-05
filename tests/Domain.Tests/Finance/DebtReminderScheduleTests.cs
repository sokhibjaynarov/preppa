using Oshpazim.Domain.Finance;

namespace Oshpazim.Domain.Tests.Finance;

/// <summary>DebtReminders (SPEC "Background job'lar"): Friday 16:00 Asia/Tashkent, once per customer and week.</summary>
public sealed class DebtReminderScheduleTests
{
    private static DateTimeOffset Tashkent(int month, int day, int hour, int minute = 0) =>
        new DateTimeOffset(2026, month, day, hour, minute, 0, TimeSpan.FromHours(5));

    [Theory]
    [InlineData(12, 4, 16, 0, true)] // Friday 16:00
    [InlineData(12, 4, 19, 59, true)]
    [InlineData(12, 4, 15, 59, false)]
    [InlineData(12, 4, 20, 0, false)] // a late Hangfire run: wait for the next Friday
    [InlineData(12, 5, 9, 0, false)] // Saturday morning
    [InlineData(12, 3, 16, 0, false)] // Thursday
    public void SendsOnlyInTheFridayWindow(int month, int day, int hour, int minute, bool expected) =>
        Assert.Equal(expected, DebtReminderSchedule.InWindow(Tashkent(month, day, hour, minute)));

    [Fact]
    public void WeekKey_IsTheTashkentMonday()
    {
        Assert.Equal("2026-11-30", DebtReminderSchedule.WeekKey(Tashkent(12, 4, 16)));
        Assert.Equal("2026-11-30", DebtReminderSchedule.WeekKey(Tashkent(11, 30, 0, 1)));
        Assert.Equal("2026-12-07", DebtReminderSchedule.WeekKey(Tashkent(12, 7, 0, 0)));
        // 23:30 UTC on Sunday is already Monday in Tashkent
        Assert.Equal("2026-12-07", DebtReminderSchedule.WeekKey(new DateTimeOffset(2026, 12, 6, 19, 30, 0, TimeSpan.Zero)));
    }

    [Fact]
    public void Cron_IsFriday1100Utc() => Assert.Equal("0 11 * * 5", DebtReminderSchedule.Cron);
}
