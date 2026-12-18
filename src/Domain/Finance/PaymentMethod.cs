namespace Preppa.Domain.Finance;

/// <summary>How a customer payment actually arrived. Cook invoices use <see cref="InvoicePaymentMethod"/>.</summary>
public enum PaymentMethod
{
    Cash,
    Card,
    Click,
    Payme,
}
