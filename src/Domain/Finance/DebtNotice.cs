namespace Oshpazim.Domain.Finance;

/// <summary>What a <see cref="DebtNotice"/> was sent for.</summary>
public enum DebtNoticeKind
{
    /// <summary>The Friday reminder (DebtReminders); the key is the Tashkent Monday of the week.</summary>
    Weekly,

    /// <summary>The cook's "Hisob-kitob yuborish"; the key is the request's client_request_id.</summary>
    Statement,
}

/// <summary>
/// A debt message sent to a customer (step 10). Unique per customer, kind and key: the row is inserted in the
/// transaction that queues the message, so a job run twice or a repeated request sends it once.
/// </summary>
public sealed class DebtNotice : ICookOwned
{
    public long Id { get; set; }

    public long CookId { get; set; }

    public long CookCustomerId { get; set; }

    public DebtNoticeKind Kind { get; set; }

    public required string NoticeKey { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
