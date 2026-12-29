namespace Preppa.Domain.Orders;

/// <summary>
/// A customer's order for one daily menu. Amounts are whole so'm and
/// <see cref="Total"/> = <see cref="Subtotal"/> + <see cref="DeliveryFee"/> − <see cref="Discount"/>.
/// </summary>
public sealed class Order : ICookOwned
{
    public long Id { get; set; }

    public long CookId { get; set; }

    public long MenuId { get; set; }

    public long CookCustomerId { get; set; }

    /// <summary>
    /// The address the order goes to, for grouping only (what is shown comes from <see cref="AddressSnapshot"/>); null for
    /// a pickup order, whose snapshot holds the cook's pickup place.
    /// </summary>
    public long? AddressId { get; set; }

    /// <summary>Delivery, taxi or pickup (19-qadam); set with the fee when the order is placed.</summary>
    public OrderFulfillment Fulfillment { get; set; } = OrderFulfillment.Delivery;

    /// <summary>Straight-line km from the kitchen at order time (0.1 km), when the terms needed it.</summary>
    public decimal? DeliveryKm { get; set; }

    /// <summary>Taxi only: the customer pays the driver (nothing of it is in <see cref="Total"/>).</summary>
    public bool CustomerPaysDriver { get; set; }

    /// <summary>Pickup only: when the cook said it is ready (the customer was told once).</summary>
    public DateTimeOffset? ReadyAt { get; set; }

    /// <summary>
    /// The address fields at order time (<see cref="Cooks.AddressSnapshot"/> as jsonb): lists and history read this, so a
    /// later edit or deactivation of the address does not change the order.
    /// </summary>
    public string AddressSnapshot { get; set; } = "{}";

    public OrderStatus Status { get; set; } = OrderStatus.Accepted;

    public long Subtotal { get; set; }

    public long DeliveryFee { get; set; }

    public long Discount { get; set; }

    public long Total { get; set; }

    public OrderPaymentMethod PaymentMethod { get; set; }

    public PaidStatus PaidStatus { get; set; } = PaidStatus.Unpaid;

    public string? Comment { get; set; }

    public DateTimeOffset? DeliveredAt { get; set; }

    /// <summary>User id of whoever placed it: the customer, or the cook for a phone order.</summary>
    public long CreatedBy { get; set; }

    /// <summary>Idempotency key: a repeated submit returns the same order.</summary>
    public Guid ClientRequestId { get; set; }

    /// <summary>Null: nothing special, or placed by a release that did not know it.</summary>
    public OrderSource? Source { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
