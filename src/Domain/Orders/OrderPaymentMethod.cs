namespace Oshpazim.Domain.Orders;

/// <summary>How the customer intends to pay: cash or a card transfer (no credit, "nasiya", since 2026-12-07).</summary>
public enum OrderPaymentMethod
{
    Cash,
    Card,
}
