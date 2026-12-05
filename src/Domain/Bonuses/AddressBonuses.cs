namespace Oshpazim.Domain.Bonuses;

/// <summary>A live (not cancelled) order of the closing menu, as the bonus calculation sees it. Whole so'm.
/// <see cref="Shared"/> false (a personal address): it neither counts towards a threshold nor gets a bonus.</summary>
public sealed record BonusOrder(long OrderId, long AddressId, long Subtotal, long DeliveryFee, bool Shared = true);

/// <summary>
/// An active address threshold rule. <see cref="AddressId"/> null applies to every address. <see cref="DiscountPercent"/>
/// is set for <see cref="BonusType.Discount"/> (1–100), <see cref="GiftText"/> for <see cref="BonusType.Gift"/>.
/// </summary>
public sealed record BonusRuleInput(long Id, long? AddressId, BonusType Type, int Threshold, int? DiscountPercent, string? GiftText);

/// <summary>One rule applied to one order; <see cref="Amount"/> is the so'm it took off (0 for a gift).</summary>
public sealed record AppliedBonus(long RuleId, BonusType Type, long Amount, string? GiftText);

/// <summary>An order's final amounts after the address bonuses: Total = Subtotal + DeliveryFee − Discount, never below 0.</summary>
public sealed record OrderBonus(long OrderId, long DeliveryFee, long Discount, long Total, IReadOnlyList<AppliedBonus> Applied);

/// <summary>
/// Address threshold bonuses (SPEC "Bonuslar, to'lov va qarz hisobi"), computed once and finally when the deadline
/// closes the menu:
/// <list type="bullet">
/// <item>An address counts its live orders of the menu; cancelled orders are never passed in, so they do not count.</item>
/// <item>Per address and per bonus type only the highest reached threshold applies. On equal thresholds the address's own
/// rule beats an all-address rule, then the larger discount, then the older rule.</item>
/// <item>Different types add up: free delivery removes the delivery fee, a discount takes a whole-so'm percent of the
/// dishes (subtotal, rounded down; never the delivery fee), a gift goes to the packing list.</item>
/// </list>
/// </summary>
public static class AddressBonuses
{
    public static IReadOnlyList<OrderBonus> Apply(IReadOnlyCollection<BonusOrder> orders, IReadOnlyCollection<BonusRuleInput> rules)
    {
        ArgumentNullException.ThrowIfNull(orders);
        ArgumentNullException.ThrowIfNull(rules);

        var result = new List<OrderBonus>(orders.Count);
        foreach (var order in orders.Where(order => !order.Shared))
        {
            result.Add(new OrderBonus(order.OrderId, order.DeliveryFee, 0, order.Subtotal + order.DeliveryFee, []));
        }

        foreach (var address in orders.Where(order => order.Shared).GroupBy(order => order.AddressId))
        {
            var reached = Reached(address.Key, address.Count(), rules);
            foreach (var order in address)
            {
                result.Add(ApplyTo(order, reached));
            }
        }

        return result.OrderBy(order => order.OrderId).ToList();
    }

    /// <summary>The rules an address with <paramref name="count"/> live orders gets: at most one per type.</summary>
    public static IReadOnlyList<BonusRuleInput> Reached(long addressId, int count, IReadOnlyCollection<BonusRuleInput> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return rules
            .Where(rule => (rule.AddressId is null || rule.AddressId == addressId) && rule.Threshold <= count)
            .GroupBy(rule => rule.Type)
            .Select(type => type
                .OrderByDescending(rule => rule.Threshold)
                .ThenByDescending(rule => rule.AddressId is not null)
                .ThenByDescending(rule => rule.DiscountPercent ?? 0)
                .ThenBy(rule => rule.Id)
                .First())
            .OrderBy(rule => rule.Type)
            .ToList();
    }

    /// <summary>A whole-so'm percent of <paramref name="subtotal"/>, rounded down.</summary>
    public static long Discount(long subtotal, int percent)
    {
        if (percent is < 1 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(percent), percent, "A discount is 1–100 percent.");
        }

        return subtotal * percent / 100;
    }

    private static OrderBonus ApplyTo(BonusOrder order, IReadOnlyList<BonusRuleInput> reached)
    {
        var deliveryFee = order.DeliveryFee;
        var discount = 0L;
        var applied = new List<AppliedBonus>(reached.Count);
        foreach (var rule in reached)
        {
            switch (rule.Type)
            {
                case BonusType.FreeDelivery:
                    applied.Add(new AppliedBonus(rule.Id, rule.Type, deliveryFee, null));
                    deliveryFee = 0;
                    break;

                case BonusType.Discount:
                    var amount = Discount(order.Subtotal, rule.DiscountPercent
                        ?? throw new InvalidOperationException($"Discount rule {rule.Id} has no percent."));
                    applied.Add(new AppliedBonus(rule.Id, rule.Type, amount, null));
                    discount += amount;
                    break;

                case BonusType.Gift:
                    applied.Add(new AppliedBonus(rule.Id, rule.Type, 0, rule.GiftText));
                    break;

                default:
                    throw new InvalidOperationException($"Unknown bonus type {rule.Type}.");
            }
        }

        var total = Math.Max(0, order.Subtotal + deliveryFee - discount);
        return new OrderBonus(order.OrderId, deliveryFee, discount, total, applied);
    }
}
