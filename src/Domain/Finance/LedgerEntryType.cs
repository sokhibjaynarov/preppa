namespace Oshpazim.Domain.Finance;

public enum LedgerEntryType
{
    /// <summary>A delivered order: negative amount (the customer owes).</summary>
    OrderCharge,

    /// <summary>A payment: positive amount.</summary>
    Payment,

    /// <summary>A manual correction: either sign, never zero.</summary>
    Adjustment,

    /// <summary>
    /// Money given back to the customer (step 10, owner 2026-12-05: no customer credit): what an order had paid over its
    /// total after a cancel or a smaller edit on a closed menu. Negative amount, always on an order.
    /// </summary>
    Refund,
}
