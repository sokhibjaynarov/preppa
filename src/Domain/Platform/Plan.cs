namespace Oshpazim.Domain.Platform;

/// <summary>Platform subscription plan. Prices are whole so'm.</summary>
public sealed class Plan
{
    public long Id { get; set; }

    public required string Name { get; set; }

    public long MonthlyPrice { get; set; }

    public long PerOrderPrice { get; set; }

    public int TrialDays { get; set; }

    public bool Active { get; set; } = true;

    public DateTimeOffset CreatedAt { get; set; }
}
