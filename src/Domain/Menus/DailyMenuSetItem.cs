namespace Oshpazim.Domain.Menus;

/// <summary>
/// The composition of a set row on a daily menu, copied from the catalog when the row is written and never changed
/// after publishing: an order always holds the composition of the moment it was placed.
/// </summary>
public sealed class DailyMenuSetItem : ICookOwned
{
    public long Id { get; set; }

    public long CookId { get; set; }

    /// <summary>The set row (<see cref="DailyMenuItem.SetId"/> set).</summary>
    public long MenuItemId { get; set; }

    public long DishId { get; set; }

    public int Qty { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
