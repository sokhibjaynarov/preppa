namespace Oshpazim.Domain.Orders;

/// <summary>An order line. <see cref="LineTotal"/> = <see cref="Qty"/> × <see cref="UnitPrice"/>, whole so'm.</summary>
public sealed class OrderItem : ICookOwned
{
    public long Id { get; set; }

    public long CookId { get; set; }

    public long OrderId { get; set; }

    public long MenuItemId { get; set; }

    public int Qty { get; set; }

    public long UnitPrice { get; set; }

    public long LineTotal { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
