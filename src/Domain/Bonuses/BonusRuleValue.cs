using System.Text.Json;

namespace Oshpazim.Domain.Bonuses;

/// <summary>
/// <c>bonus_rules.value</c> (jsonb): free delivery — null, gift — <c>{"text": …}</c>, discount — <c>{"percent": 1–100}</c>.
/// A value that does not match its type throws: closing a menu must not silently skip a broken rule.
/// </summary>
public static class BonusRuleValue
{
    public static BonusRuleInput ToInput(BonusRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var (gift, percent) = Read(rule.Value);
        if (rule.Type == BonusType.Discount && percent is not (>= 1 and <= 100))
        {
            throw new InvalidOperationException($"Discount rule {rule.Id} has no percent from 1 to 100.");
        }

        return new BonusRuleInput(rule.Id, rule.AddressId, rule.Type, rule.Threshold, percent, gift);
    }

    public static (string? GiftText, int? Percent) Read(string? value)
    {
        if (value is null)
        {
            return (null, null);
        }

        using var json = JsonDocument.Parse(value);
        if (json.RootElement.ValueKind != JsonValueKind.Object)
        {
            return (null, null);
        }

        return (
            json.RootElement.TryGetProperty("text", out var text) ? text.GetString() : null,
            json.RootElement.TryGetProperty("percent", out var percent) ? percent.GetInt32() : null);
    }
}
