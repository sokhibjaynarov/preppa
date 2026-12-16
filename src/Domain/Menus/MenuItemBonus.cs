namespace Preppa.Domain.Menus;

/// <summary>
/// A bonus given with each portion of a menu row (a dish sold on its own or a set; never a hidden component row), in the
/// cook's order (<see cref="Position"/>). Fixed once the menu is published, like the price.
/// </summary>
public sealed class MenuItemBonus : ICookOwned
{
    public long Id { get; set; }

    public long CookId { get; set; }

    public long MenuItemId { get; set; }

    public long BonusItemId { get; set; }

    public short Position { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
