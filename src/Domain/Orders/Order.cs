namespace Oshpazim.Domain.Orders;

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

    /// <summary>The address the order goes to: grouping and bonuses. What is shown comes from <see cref="AddressSnapshot"/>.</summary>
    public long AddressId { get; set; }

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

    /// <summary>
    /// When the cook was told this order took the customer over the credit limit (warn-only cooks). Set once, in the
    /// transaction that queues the message, so the cook hears about one order once, however often it changes.
    /// </summary>
    public DateTimeOffset? CreditAlertSentAt { get; set; }

    /// <summary>Idempotency key: a repeated submit returns the same order.</summary>
    public Guid ClientRequestId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
