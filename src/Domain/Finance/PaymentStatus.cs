namespace Oshpazim.Domain.Finance;

public enum PaymentStatus
{
    /// <summary>Counted in the balance.</summary>
    Confirmed,

    /// <summary>Entered by a courier; not counted until the cook confirms it.</summary>
    Pending,
}
