namespace Oshpazim.Domain.Bonuses;

/// <summary>
/// An address threshold bonus. A null <see cref="AddressId"/> applies to all of the cook's addresses.
/// <see cref="Value"/> is raw JSON (jsonb), e.g. the gift or the discount percent.
/// </summary>
public sealed class BonusRule : ICookOwned
{
    public long Id { get; set; }

    public long CookId { get; set; }

    public long? AddressId { get; set; }

    public BonusType Type { get; set; }

    /// <summary>Orders per address per day needed to reach the bonus.</summary>
    public int Threshold { get; set; }

    public string? Value { get; set; }

    public bool Active { get; set; } = true;

    public DateTimeOffset CreatedAt { get; set; }
}
