namespace Preppa.Domain.Finance;

/// <summary>
/// How a cook's invoice was paid (step 19c): by hand (cash, card) or through a payment app. Customer payments have their
/// own <see cref="PaymentMethod"/> (cash and card only); the two never share a database check.
/// </summary>
public enum InvoicePaymentMethod
{
    Cash,
    Card,
    Click,
    Payme,
    Uzum,
    Alif,
    Paylov,

    /// <summary>Spelled so the database and API name is <c>uzqr</c>, as WLCM writes it.</summary>
    Uzqr,
}
