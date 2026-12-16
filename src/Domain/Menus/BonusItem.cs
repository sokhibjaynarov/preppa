namespace Preppa.Domain.Menus;

/// <summary>
/// A free extra the cook gives with a portion ("Non", "Salat", "Qahva"): a catalog item with no price, chosen per menu row
/// (<see cref="MenuItemBonus"/>). The name is unique per cook ignoring case, archived ones included.
/// </summary>
public sealed class BonusItem : ICookOwned
{
    /// <summary>Longest name (SPEC "Har bir taomga bonus" §1.4).</summary>
    public const int MaxName = 30;

    /// <summary>Bonuses on one menu row at most.</summary>
    public const int MaxPerItem = 5;

    /// <summary>Bonus items per cook at most, archived ones included.</summary>
    public const int MaxPerCook = 30;

    public long Id { get; set; }

    public long CookId { get; set; }

    public required string Name { get; set; }

    /// <summary>Cloudflare R2 object key of the optional photo (shown to the cook only).</summary>
    public string? PhotoKey { get; set; }

    public bool Archived { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
