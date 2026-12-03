namespace Oshpazim.Domain.Analytics;

/// <summary>
/// One row of the <c>v_cook_daily_stats</c> materialized view: a cook's day in Asia/Tashkent.
/// Every metric (panel, owner bot, reports) is computed from these rows.
/// </summary>
public sealed class CookDailyStat : ICookOwned
{
    public long CookId { get; set; }

    public DateOnly Date { get; set; }

    /// <summary>The cook had an open, closed or delivered menu for this date.</summary>
    public bool MenuPublished { get; set; }

    /// <summary>Non-cancelled orders placed this day.</summary>
    public long Orders { get; set; }

    /// <summary>Sum of non-cancelled order totals, whole so'm, paid or not.</summary>
    public long Gmv { get; set; }

    /// <summary>Distinct customers among this day's non-cancelled orders.</summary>
    public long UniqueCustomers { get; set; }
}
