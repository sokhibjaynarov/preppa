namespace Oshpazim.Domain.Analytics;

public enum EventType
{
    MenuPublished,
    OrderCreated,
    OrderCancelled,
    MenuClosed,
    SummarySent,
    PaymentMarked,
    CookRegistered,
    GroupLinked,
    GroupUnlinked,

    /// <summary>Step 16: a customer uploaded a card payment receipt.</summary>
    ReceiptUploaded,
    ReceiptConfirmed,
    ReceiptRejected,
}
