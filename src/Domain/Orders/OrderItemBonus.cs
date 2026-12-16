namespace Preppa.Domain.Orders;

/// <summary>
/// An order line's copy of its menu row's bonuses, written when the line is written: a rename or an archive later never
/// changes a placed order.
/// </summary>
public sealed class OrderItemBonus : ICookOwned
{
    public long Id { get; set; }

    public long CookId { get; set; }

    public long OrderItemId { get; set; }

    /// <summary>History only (the bonus as it is now); <see cref="Name"/> is what the order shows.</summary>
    public long BonusItemId { get; set; }

    public required string Name { get; set; }

    public short Position { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
