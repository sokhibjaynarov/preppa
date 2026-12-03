namespace Oshpazim.Domain.Finance;

/// <summary>
/// A debt-book entry for one cook and customer. Signed whole so'm: the balance is the sum
/// of <see cref="Amount"/>, and a negative balance is debt.
/// </summary>
public sealed class LedgerEntry : ICookOwned
{
    public long Id { get; set; }

    public long CookId { get; set; }

    public long CookCustomerId { get; set; }

    public LedgerEntryType Type { get; set; }

    public long Amount { get; set; }

    public long? OrderId { get; set; }

    public long? PaymentId { get; set; }

    /// <summary>User id of whoever made the entry; null for jobs.</summary>
    public long? CreatedBy { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
