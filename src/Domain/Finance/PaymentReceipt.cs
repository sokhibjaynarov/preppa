namespace Preppa.Domain.Finance;

public enum ReceiptStatus
{
    /// <summary>Uploaded; the cook has not decided yet.</summary>
    Pending,

    /// <summary>The cook accepted the transfer: the order is paid (the ledger payment is written at menu close).</summary>
    Confirmed,

    /// <summary>The cook rejected it (or the order changed away from card): the customer may upload another.</summary>
    Rejected,
}

/// <summary>
/// A card transfer receipt (SPEC "Karta cheki", step 16). The image is never in the database: it is re-encoded, encrypted
/// (AES-256-GCM, key <see cref="KeyId"/>) and stored in the private receipts bucket under <see cref="ObjectKey"/>.
/// Deleted with its object 90 days after upload (PurgeExpiredReceipts); the payment and ledger stay.
/// </summary>
public sealed class PaymentReceipt : ICookOwned
{
    public const int MaxRejectReason = 200;

    public const int AttemptsPerOrder = 5;

    public long Id { get; set; }

    public long CookId { get; set; }

    public long CookCustomerId { get; set; }

    public long OrderId { get; set; }

    public ReceiptStatus Status { get; set; }

    /// <summary>The order total when uploaded (the cook sees "summa o'zgargan" when it differs now).</summary>
    public long AmountAtUpload { get; set; }

    /// <summary>
    /// What the cook accepted: the order total then, after the close what was still left of it. Set only on a confirmed receipt.
    /// </summary>
    public long? ConfirmedAmount { get; set; }

    /// <summary>The cook's card when uploaded (last four digits), so a card change shows on the review screen.</summary>
    public string? CardLast4 { get; set; }

    public string? CardHolder { get; set; }

    public string? RejectReason { get; set; }

    /// <summary>The ledger payment written for it (at menu close, or at confirm on a closed menu).</summary>
    public long? PaymentId { get; set; }

    /// <summary>The object in the receipts bucket: <c>{cookId}/{guid}</c>, no personal data.</summary>
    public required string ObjectKey { get; set; }

    /// <summary>The encryption key's id (rotation: older keys stay readable).</summary>
    public required string KeyId { get; set; }

    /// <summary>The encrypted object's size in bytes.</summary>
    public int SizeBytes { get; set; }

    /// <summary>The Mini App's request id: a repeated upload returns this receipt, not a second one.</summary>
    public Guid ClientRequestId { get; set; }

    /// <summary>The customer's user id.</summary>
    public long UploadedBy { get; set; }

    /// <summary>The cook's (owner's) user id; null while pending or when rejected by the system (order changed).</summary>
    public long? DecidedBy { get; set; }

    public DateTimeOffset? DecidedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// The outbox for deleting receipt objects from R2 (a platform table, no cook data beyond the key): queued in the same
/// transaction that deletes or never creates the row, deleted by ReceiptDeletions with backoff. A missing object is success.
/// </summary>
public sealed class ReceiptDeletion
{
    public long Id { get; set; }

    public required string ObjectKey { get; set; }

    public int Attempts { get; set; }

    public DateTimeOffset NextAttemptAt { get; set; }

    public string? LastError { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
