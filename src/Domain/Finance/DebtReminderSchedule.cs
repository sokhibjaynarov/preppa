using System.Globalization;

namespace Oshpazim.Domain.Finance;

/// <summary>
/// DebtReminders (SPEC "Background job'lar", step 10): Friday 16:00 Asia/Tashkent, once per customer and week. A run
/// that comes late (the server was down at 16:00) sends only until 20:00; after that the reminder waits for the next
/// Friday rather than arriving on a Saturday morning (plan decision 11).
/// </summary>
public static class DebtReminderSchedule
{
    /// <summary>Friday 16:00 Tashkent (+05:00) is 11:00 UTC.</summary>
    public const string Cron = "0 11 * * 5";

    public static readonly TimeOnly From = new(16, 0);

    public static readonly TimeOnly Until = new(20, 0);

    public static bool InWindow(DateTimeOffset now)
    {
        var local = now.ToOffset(TashkentTime.Offset);
        var time = TimeOnly.FromDateTime(local.DateTime);
        return local.DayOfWeek == DayOfWeek.Friday && time >= From && time < Until;
    }

    /// <summary>The week's key in <c>debt_notices</c>: the Tashkent Monday of <paramref name="now"/>, <c>yyyy-MM-dd</c>.</summary>
    public static string WeekKey(DateTimeOffset now)
    {
        var today = TashkentTime.Today(now);
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        return monday.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }
}
