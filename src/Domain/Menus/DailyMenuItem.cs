namespace Oshpazim.Domain.Menus;

/// <summary>
/// A dish or a set (step 17) on a daily menu, with that day's price and portion limit. Exactly one of
/// <see cref="DishId"/> and <see cref="SetId"/> is set (CHECK).
/// </summary>
public sealed class DailyMenuItem : ICookOwned
{
    public long Id { get; set; }

    public long CookId { get; set; }

    public long MenuId { get; set; }

    /// <summary>The dish; null on a set row.</summary>
    public long? DishId { get; set; }

    /// <summary>The catalog set (step 17); null on a dish row. Its composition is copied to <see cref="DailyMenuSetItem"/>.</summary>
    public long? SetId { get; set; }

    /// <summary>
    /// A dish row the customer sees and buys on its own. False: a hidden portion row of a set component (step 17):
    /// it only carries the shared portion limit, is never sold alone, never in the post's dish list or the dish ranking.
    /// Set rows keep true.
    /// </summary>
    public bool Listed { get; set; } = true;

    public long Price { get; set; }

    /// <summary>Null means unlimited.</summary>
    public int? PortionLimit { get; set; }

    /// <summary>Changed only by the atomic UPDATE that checks the portion limit.</summary>
    public int SoldCount { get; set; }

    public bool SoldOut { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
