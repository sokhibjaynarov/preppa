namespace Oshpazim.Domain.Menus;

/// <summary>A dish on a daily menu, with that day's price and portion limit.</summary>
public sealed class DailyMenuItem : ICookOwned
{
    public long Id { get; set; }

    public long CookId { get; set; }

    public long MenuId { get; set; }

    public long DishId { get; set; }

    public long Price { get; set; }

    /// <summary>Null means unlimited.</summary>
    public int? PortionLimit { get; set; }

    /// <summary>Changed only by the atomic UPDATE that checks the portion limit.</summary>
    public int SoldCount { get; set; }

    public bool SoldOut { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
