namespace Oshpazim.Domain.Menus;

/// <summary>A cook's menu for one day.</summary>
public sealed class DailyMenu : ICookOwned
{
    public long Id { get; set; }

    public long CookId { get; set; }

    /// <summary>The menu's day in Asia/Tashkent.</summary>
    public DateOnly Date { get; set; }

    /// <summary>Orders are accepted until this instant; the server checks it.</summary>
    public DateTimeOffset DeadlineAt { get; set; }

    public DateTimeOffset? DeliveryFrom { get; set; }

    public DateTimeOffset? DeliveryTo { get; set; }

    public MenuStatus Status { get; set; } = MenuStatus.Draft;

    /// <summary>What the menu sells (step 17): dishes, sets or both. Changes only before publishing.</summary>
    public MenuSellMode SellMode { get; set; } = MenuSellMode.Separate;

    public DateTimeOffset? PublishAt { get; set; }

    public DateTimeOffset? ClosedAt { get; set; }

    /// <summary>Consecutive failed CloseDeadlines attempts for this menu; reset when it closes.</summary>
    public int CloseFailures { get; set; }

    /// <summary>The error of the last failed close attempt.</summary>
    public string? LastCloseError { get; set; }

    /// <summary>When DeadlineReminders sent the cook the status 30 minutes before the deadline (once per menu).</summary>
    public DateTimeOffset? CookReminderSentAt { get; set; }

    /// <summary>When DeadlineReminders sent customers the reminder 15 minutes before the deadline (once per menu).</summary>
    public DateTimeOffset? CustomerReminderSentAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
