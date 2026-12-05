namespace Oshpazim.Domain.Analytics;

/// <summary>How a cook's report groups days (step 12, plan decisions 2–3).</summary>
public enum ReportGranularity
{
    Day,
    Week,
    Month,
}

/// <summary>A report period: Asia/Tashkent dates from <see cref="Start"/> to <see cref="End"/>, both included.</summary>
public readonly record struct ReportRange(DateOnly Start, DateOnly End)
{
    public bool Contains(DateOnly date) => date >= Start && date <= End;
}

/// <summary>
/// The periods of the cook's reports (SPEC "Oshpaz paneli" 9, step 12): a day, a Monday–Sunday week or a calendar month,
/// all Asia/Tashkent. A window is the last 14 days, 8 weeks or 12 months, oldest first, the last one holding today.
/// </summary>
public static class ReportPeriods
{
    public const int DayBuckets = 14;
    public const int WeekBuckets = 8;
    public const int MonthBuckets = 12;

    public static int BucketCount(ReportGranularity granularity) => granularity switch
    {
        ReportGranularity.Day => DayBuckets,
        ReportGranularity.Week => WeekBuckets,
        ReportGranularity.Month => MonthBuckets,
        _ => throw new ArgumentOutOfRangeException(nameof(granularity)),
    };

    /// <summary>The period of <paramref name="granularity"/> that holds <paramref name="date"/>.</summary>
    public static ReportRange BucketOf(ReportGranularity granularity, DateOnly date)
    {
        switch (granularity)
        {
            case ReportGranularity.Day:
                return new ReportRange(date, date);
            case ReportGranularity.Week:
                var monday = date.AddDays(-(CookMetrics.IsoDay(date) - 1));
                return new ReportRange(monday, monday.AddDays(6));
            case ReportGranularity.Month:
                var first = new DateOnly(date.Year, date.Month, 1);
                return new ReportRange(first, first.AddMonths(1).AddDays(-1));
            default:
                throw new ArgumentOutOfRangeException(nameof(granularity));
        }
    }

    /// <summary>The report's periods ending with the one that holds <paramref name="today"/>, oldest first.</summary>
    public static IReadOnlyList<ReportRange> Window(ReportGranularity granularity, DateOnly today)
    {
        var buckets = new List<ReportRange>(BucketCount(granularity));
        var bucket = BucketOf(granularity, today);
        for (var i = 0; i < BucketCount(granularity); i++)
        {
            buckets.Add(bucket);
            bucket = BucketOf(granularity, bucket.Start.AddDays(-1));
        }

        buckets.Reverse();
        return buckets;
    }

    /// <summary>The UTC instants <c>[Start 00:00 Tashkent, End + 1 day 00:00 Tashkent)</c>, for money read by <c>created_at</c>.</summary>
    public static (DateTimeOffset From, DateTimeOffset To) Instants(ReportRange range) =>
        (TashkentTime.At(range.Start, TimeOnly.MinValue), TashkentTime.At(range.End.AddDays(1), TimeOnly.MinValue));

    /// <summary>Whether the instant falls on a Tashkent day of the range.</summary>
    public static bool Contains(ReportRange range, DateTimeOffset instant) => range.Contains(TashkentTime.Today(instant));

    /// <summary>"O'rtacha chek" (SPEC "Metrikalar ta'riflari"): sales / orders, whole so'm rounded down; 0 without orders.</summary>
    public static long AverageCheck(long sales, long orders) => orders <= 0 ? 0 : sales / orders;
}
