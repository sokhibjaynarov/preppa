namespace Oshpazim.Domain.Finance;

public enum LedgerEntryType
{
    /// <summary>A delivered order: negative amount (the customer owes).</summary>
    OrderCharge,

    /// <summary>A payment: positive amount.</summary>
    Payment,

    /// <summary>A manual correction: either sign, never zero.</summary>
    Adjustment,
}
