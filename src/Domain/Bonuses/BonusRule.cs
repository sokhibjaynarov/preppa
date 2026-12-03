namespace Oshpazim.Domain.Bonuses;

/// <summary>
/// An office threshold bonus. A null <see cref="OfficeId"/> applies to all of the cook's offices.
/// <see cref="Value"/> is raw JSON (jsonb), e.g. the gift or the discount percent.
/// </summary>
public sealed class BonusRule : ICookOwned
{
    public long Id { get; set; }

    public long CookId { get; set; }

    public long? OfficeId { get; set; }

    public BonusType Type { get; set; }

    /// <summary>Orders per office per day needed to reach the bonus.</summary>
    public int Threshold { get; set; }

    public string? Value { get; set; }

    public bool Active { get; set; } = true;

    public DateTimeOffset CreatedAt { get; set; }
}
