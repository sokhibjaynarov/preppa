using Oshpazim.Domain.Bonuses;

namespace Oshpazim.Api.Cooks;

/// <summary>
/// An office's progress towards its bonus thresholds today (SPEC "Bonuslar"): shown before the deadline only; the
/// bonus itself is applied once, when the deadline closes the menu (step 7). The cook's "Bugun" screen and the
/// customer's menu use the same calculation.
/// </summary>
internal static class OfficeBonusProgress
{
    /// <param name="rules">The cook's bonus rules; inactive ones and other offices' are skipped.</param>
    /// <param name="orders">The office's live (not cancelled) orders of the menu.</param>
    public static List<BonusProgress> For(IEnumerable<BonusRule> rules, long officeId, int orders) =>
        rules.Where(rule => rule.Active && (rule.OfficeId is null || rule.OfficeId == officeId))
            .OrderBy(rule => rule.Type).ThenBy(rule => rule.Threshold)
            .Select(rule =>
            {
                var view = CookOfficeEndpoints.ToResponse(rule);
                return new BonusProgress(
                    rule.Id, rule.Type, rule.Threshold, orders >= rule.Threshold, Math.Max(0, rule.Threshold - orders),
                    view.GiftText, view.DiscountPercent);
            })
            .ToList();
}
