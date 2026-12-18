namespace Preppa.Domain.Finance;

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

    /// <summary>The plan the amount was made from, when it was generated (null on rows from before step 11).</summary>
    public long? PlanId { get; set; }

    /// <summary>The plan's monthly price at generation time (whole so'm).</summary>
    public long MonthlyPrice { get; set; }

    /// <summary>The plan's per-order price at generation time (whole so'm).</summary>
    public long PerOrderPrice { get; set; }

    /// <summary>The cook's billed orders of the period: <c>Amount = MonthlyPrice + PerOrderPrice × OrderCount</c>.</summary>
    public long OrderCount { get; set; }

    public InvoiceStatus Status { get; set; } = InvoiceStatus.Pending;

    public DateTimeOffset DueAt { get; set; }

    public DateTimeOffset? PaidAt { get; set; }

    public InvoicePaymentMethod? Method { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
