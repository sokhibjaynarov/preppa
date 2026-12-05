namespace Oshpazim.Domain.Platform;

/// <summary>
/// Plan validation (plan decision 13). The caps only stop typos (an extra zero must not reach a cook's invoice); the
/// real prices are the owner's, entered in the admin panel.
/// </summary>
public static class PlanRules
{
    public const int MaxNameLength = 64;

    public const long MaxMonthlyPrice = 10_000_000;

    public const long MaxPerOrderPrice = 100_000;

    public const int MaxTrialDays = 90;

    /// <summary>Errors by field (<c>name</c>, <c>monthlyPrice</c>, <c>perOrderPrice</c>, <c>trialDays</c>); empty: valid.</summary>
    public static Dictionary<string, string[]> Validate(string? name, long monthlyPrice, long perOrderPrice, int trialDays)
    {
        var errors = new Dictionary<string, string[]>();
        var trimmed = name?.Trim() ?? "";
        if (trimmed.Length == 0 || trimmed.Length > MaxNameLength)
        {
            errors["name"] = [$"From 1 to {MaxNameLength} characters."];
        }

        if (monthlyPrice is < 0 or > MaxMonthlyPrice)
        {
            errors["monthlyPrice"] = [$"From 0 to {MaxMonthlyPrice}."];
        }

        if (perOrderPrice is < 0 or > MaxPerOrderPrice)
        {
            errors["perOrderPrice"] = [$"From 0 to {MaxPerOrderPrice}."];
        }

        if (trialDays is < 0 or > MaxTrialDays)
        {
            errors["trialDays"] = [$"From 0 to {MaxTrialDays}."];
        }

        return errors;
    }
}
