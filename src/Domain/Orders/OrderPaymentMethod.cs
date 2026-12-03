namespace Oshpazim.Domain.Orders;

/// <summary>How the customer intends to pay; <see cref="Credit"/> is "nasiya".</summary>
public enum OrderPaymentMethod
{
    Cash,
    Card,
    Credit,
}
