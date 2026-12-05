namespace Oshpazim.Domain.Bonuses;

/// <summary>A bonus applied when a menu closed. <see cref="Amount"/> is whole so'm.</summary>
public sealed class BonusApplication : ICookOwned
{
    public long Id { get; set; }

    public long CookId { get; set; }

    public long RuleId { get; set; }

    public long MenuId { get; set; }

    public long AddressId { get; set; }

    public long? OrderId { get; set; }

    public long Amount { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
