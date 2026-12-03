namespace Oshpazim.Domain.Finance;

/// <summary>The platform's monthly invoice to a cook. <see cref="Amount"/> is whole so'm.</summary>
public sealed class Invoice : ICookOwned
{
    public long Id { get; set; }

    public long CookId { get; set; }

    /// <summary>First day of the billed period (inclusive).</summary>
    public DateOnly PeriodStart { get; set; }

    /// <summary>Day after the billed period (exclusive).</summary>
    public DateOnly PeriodEnd { get; set; }

    public long Amount { get; set; }

    public InvoiceStatus Status { get; set; } = InvoiceStatus.Pending;

    public DateTimeOffset DueAt { get; set; }

    public DateTimeOffset? PaidAt { get; set; }

    public PaymentMethod? Method { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
