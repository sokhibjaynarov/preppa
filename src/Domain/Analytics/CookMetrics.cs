using Oshpazim.Domain.Cooks;

namespace Oshpazim.Domain.Analytics;

/// <summary>One cook's day as the metrics read it (a <c>v_cook_daily_stats</c> row; a missing row is an empty day).</summary>
public readonly record struct CookDay(bool MenuPublished, long Orders, long Gmv)
{
    public static CookDay From(CookDailyStat stat) => new(stat.MenuPublished, stat.Orders, stat.Gmv);

    /// <summary>"Faol oshpaz (kun)": the menu was published and took at least one non-cancelled order.</summary>
    public bool Active => MenuPublished && Orders > 0;
}

/// <summary>A cook's plan prices and orders, for MRR.</summary>
public readonly record struct MrrInput(CookStatus Status, long MonthlyPrice, long PerOrderPrice, long OrdersLast30Days);

/// <summary>
/// The SPEC "Metrikalar ta'riflari" formulas, one place for the admin panel, the owner bot and the nightly report.
/// Days are Asia/Tashkent dates; a day's orders belong to their menu's date (the view's rule).
/// </summary>
public static class CookMetrics
{
    /// <summary>"Haftalik faol oshpaz": active on at least this many work days of the last 7.</summary>
    public const int WeeklyActiveMinDays = 3;

    /// <summary>"Ketib qolish xavfi" and the dashboard's "2+ ish kuni menyu chiqarmaganlar".</summary>
    public const int MissedMenuDaysAlert = 2;

    /// <summary>"Sinovi 3 kun ichida tugaydiganlar".</summary>
    public const int TrialEndingDays = 3;

    /// <summary>A day without a menu counts as missed from this Tashkent time when the cook has no default deadline.</summary>
    public static readonly TimeOnly FallbackDeadline = new(12, 0);

    /// <summary>
    /// Statuses still working with the platform (trial, active, past_due). Platform totals (active cooks, orders, GMV,
    /// the 30-day chart) count only these cooks, in the panel, <c>/stats</c> and the nightly report alike.
    /// </summary>
    public static readonly CookStatus[] WorkingStatuses = [CookStatus.Trial, CookStatus.Active, CookStatus.PastDue];

    public static bool IsWorking(CookStatus status) => status is CookStatus.Trial or CookStatus.Active or CookStatus.PastDue;

    /// <summary>ISO weekday: 1 = Monday … 7 = Sunday (<c>cooks.work_days</c>).</summary>
    public static int IsoDay(DateOnly date) => date.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)date.DayOfWeek;

    public static bool IsWorkDay(DateOnly date, IReadOnlyCollection<int> workDays) => workDays.Contains(IsoDay(date));

    /// <summary>
    /// Whether today is over for the counts: its menu's deadline passed, or (no menu) the cook's default deadline
    /// (12:00 without one). Before that, streaks and missed days count from yesterday ("Bugungi deadline hali o'tmagan
    /// bo'lsa, kechadan sanaladi").
    /// </summary>
    public static bool TodayCounts(DateTimeOffset now, DateTimeOffset? todayMenuDeadline, TimeOnly? defaultDeadline) =>
        todayMenuDeadline is { } deadline
            ? now >= deadline
            : now >= TashkentTime.At(TashkentTime.Today(now), defaultDeadline ?? FallbackDeadline);

    /// <summary>
    /// "Ketma-ket faol kunlar": unbroken active work days back from today (or yesterday, see <see cref="TodayCounts"/>).
    /// Days off are skipped, not breaks. Nothing before <paramref name="since"/> (registration or the data window).
    /// </summary>
    public static int ActiveStreak(
        Func<DateOnly, CookDay> day, IReadOnlyCollection<int> workDays, DateOnly today, bool todayCounts, DateOnly since)
    {
        var streak = 0;
        for (var date = todayCounts ? today : today.AddDays(-1); date >= since; date = date.AddDays(-1))
        {
            if (!IsWorkDay(date, workDays))
            {
                continue;
            }

            if (!day(date).Active)
            {
                break;
            }

            streak++;
        }

        return streak;
    }

    /// <summary>Work days in a row, back from today (or yesterday), with no published menu; days off are skipped.</summary>
    public static int MissedMenuDays(
        Func<DateOnly, CookDay> day, IReadOnlyCollection<int> workDays, DateOnly today, bool todayCounts, DateOnly since)
    {
        var missed = 0;
        for (var date = todayCounts ? today : today.AddDays(-1); date >= since; date = date.AddDays(-1))
        {
            if (!IsWorkDay(date, workDays))
            {
                continue;
            }

            if (day(date).MenuPublished)
            {
                break;
            }

            missed++;
        }

        return missed;
    }

    /// <summary>"Haftalik faol oshpaz": active on at least 3 work days among the last 7 days, today included.</summary>
    public static bool WeeklyActive(Func<DateOnly, CookDay> day, IReadOnlyCollection<int> workDays, DateOnly today)
    {
        var active = 0;
        for (var date = today.AddDays(-6); date <= today; date = date.AddDays(1))
        {
            if (IsWorkDay(date, workDays) && day(date).Active)
            {
                active++;
            }
        }

        return active >= WeeklyActiveMinDays;
    }

    /// <summary>"Ketib qolish xavfi": a trial or active cook who has not published a menu on 2 work days in a row.</summary>
    public static bool ChurnRisk(CookStatus status, int missedMenuDays) =>
        status is CookStatus.Trial or CookStatus.Active && missedMenuDays >= MissedMenuDaysAlert;

    /// <summary>"O'rtacha chek": GMV / orders, whole so'm rounded down; 0 without orders.</summary>
    public static long AverageCheck(long gmv, long orders) => orders == 0 ? 0 : gmv / orders;

    /// <summary>"MRR": active and past_due cooks: monthly price + per-order price × orders of the last 30 days.</summary>
    public static long Mrr(IEnumerable<MrrInput> cooks) =>
        cooks
            .Where(cook => cook.Status is CookStatus.Active or CookStatus.PastDue)
            .Sum(cook => cook.MonthlyPrice + (cook.PerOrderPrice * cook.OrdersLast30Days));

    /// <summary>Whole Tashkent days from today to the trial's last day (0: ends today; negative: over).</summary>
    public static int TrialDaysLeft(DateTimeOffset trialEndsAt, DateTimeOffset now) =>
        TashkentTime.Today(trialEndsAt).DayNumber - TashkentTime.Today(now).DayNumber;
}
