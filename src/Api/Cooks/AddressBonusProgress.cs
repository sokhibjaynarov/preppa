using Oshpazim.Domain.Bonuses;

namespace Oshpazim.Api.Cooks;

/// <summary>
/// An address's progress towards its bonus thresholds today (SPEC "Bonuslar"): shown before the deadline only; the
/// bonus itself is applied once, when the deadline closes the menu (step 7). The cook's "Bugun" screen and the
/// customer's menu use the same calculation.
/// </summary>
internal static class AddressBonusProgress
{
    /// <param name="rules">The cook's bonus rules; inactive ones and other addresses' are skipped.</param>
    /// <param name="orders">The address's live (not cancelled) orders of the menu.</param>
    public static List<BonusProgress> For(IEnumerable<BonusRule> rules, long addressId, int orders) =>
        rules.Where(rule => rule.Active && (rule.AddressId is null || rule.AddressId == addressId))
            .OrderBy(rule => rule.Type).ThenBy(rule => rule.Threshold)
            .Select(rule =>
            {
                var view = CookAddressEndpoints.ToResponse(rule);
                return new BonusProgress(
                    rule.Id, rule.Type, rule.Threshold, orders >= rule.Threshold, Math.Max(0, rule.Threshold - orders),
                    view.GiftText, view.DiscountPercent);
            })
            .ToList();
}
