namespace Oshpazim.Domain.Finance;

/// <summary>Money a customer paid the cook directly. <see cref="Amount"/> is whole so'm.</summary>
public sealed class Payment : ICookOwned
{
    public long Id { get; set; }

    public long CookId { get; set; }

    public long CookCustomerId { get; set; }

    public long Amount { get; set; }

    public PaymentMethod Method { get; set; }

    /// <summary>Click/Payme transaction id (stage 3).</summary>
    public string? ExternalId { get; set; }

    public PaymentStatus Status { get; set; }

    /// <summary>Set when a courier entered the cash amount.</summary>
    public long? CourierLinkId { get; set; }

    /// <summary>
    /// Step 13: the order a courier took this cash for. Set on courier payments, so confirming one settles exactly that
    /// order (not the customer's oldest debt). Null for the cook's own payments.
    /// </summary>
    public long? OrderId { get; set; }

    public string? Note { get; set; }

    /// <summary>The cook's request id (step 10): a repeated "To'lovni belgilash" returns this payment, not a second one.</summary>
    public Guid? ClientRequestId { get; set; }

    /// <summary>User id of whoever recorded it; null when a courier did.</summary>
    public long? CreatedBy { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
