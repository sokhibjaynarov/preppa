namespace Preppa.Domain.Finance;

public enum InvoicePaymentOrderStatus
{
    /// <summary>Claimed: the WLCM order is being created (no network call holds a transaction).</summary>
    Creating,

    /// <summary>Exists at WLCM and can be paid; every app link of the invoice is generated for it.</summary>
    Open,

    /// <summary>Its payment closed the invoice.</summary>
    Paid,

    /// <summary>Money arrived but could not be applied (invoice not pending, other amount, second payment); the owners were told.</summary>
    Unapplied,

    /// <summary>Cancelled at WLCM, or by Preppa after the invoice was closed another way.</summary>
    Cancelled,

    /// <summary>WLCM refused to create it.</summary>
    Failed,

    /// <summary>
    /// The create call's outcome is unknown (timeout, dropped connection, 409; nobody has its link), or WLCM does not know
    /// the order any more (404: made with other keys).
    /// </summary>
    Unknown,
}

/// <summary>
/// A WLCM order for a cook's invoice (step 19c). At most one live (creating or open) order per invoice; a payment found
/// on any order, live or not, goes through <c>OnlinePayments.ApplyAsync</c>.
/// </summary>
public sealed class InvoicePaymentOrder : ICookOwned
{
    public long Id { get; set; }

    public long CookId { get; set; }

    public long InvoiceId { get; set; }

    /// <summary>0 for the first order of the invoice; each new order after a failed or unknown one adds 1.</summary>
    public int Attempt { get; set; }

    /// <summary>WLCM <c>external_id</c>: <c>&lt;prefix&gt;-inv-&lt;invoiceId&gt;</c>, with <c>-r&lt;attempt&gt;</c> after the first.</summary>
    public string ExternalId { get; set; } = "";

    public long? WlcmOrderId { get; set; }

    /// <summary>The invoice amount the order was created for, whole so'm.</summary>
    public long Amount { get; set; }

    public InvoicePaymentOrderStatus Status { get; set; } = InvoicePaymentOrderStatus.Creating;

    /// <summary>The app of the latest link (the method when WLCM's gateway name is unknown).</summary>
    public InvoicePaymentMethod? LastProvider { get; set; }

    /// <summary>The app the payment came through.</summary>
    public InvoicePaymentMethod? Provider { get; set; }

    /// <summary>WLCM <c>payment_id</c> of the payment recorded on this order (applied or not).</summary>
    public long? PaymentId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public DateTimeOffset? PaidAt { get; set; }
}
