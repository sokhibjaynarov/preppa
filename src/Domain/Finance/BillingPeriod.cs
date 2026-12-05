using System.Globalization;

namespace Oshpazim.Domain.Finance;

/// <summary>A billed calendar month in Asia/Tashkent: <see cref="Start"/> inclusive, <see cref="End"/> exclusive.</summary>
public readonly record struct BillingPeriod(DateOnly Start, DateOnly End)
{
    /// <summary>The last day of the month (inclusive).</summary>
    public DateOnly LastDay => End.AddDays(-1);

    /// <summary><c>yyyy-MM</c>: the month in alert keys.</summary>
    public string Key => Start.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    /// <summary>
    /// The month before the Tashkent date of <paramref name="now"/> (plan decision 2: invoices are for the past month,
    /// as the per-order price needs its orders).
    /// </summary>
    public static BillingPeriod Previous(DateTimeOffset now)
    {
        var today = TashkentTime.Today(now);
        var thisMonth = new DateOnly(today.Year, today.Month, 1);
        return new BillingPeriod(thisMonth.AddMonths(-1), thisMonth);
    }
}
