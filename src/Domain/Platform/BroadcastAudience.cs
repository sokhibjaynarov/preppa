using Oshpazim.Domain.Cooks;

namespace Oshpazim.Domain.Platform;

/// <summary>Who a broadcast ("Xabarnoma") goes to.</summary>
public enum BroadcastAudience
{
    /// <summary>Every working cook: trial, active or past_due (never suspended or churned).</summary>
    All,

    Active,

    Trial,

    /// <summary>Cooks with an overdue pending invoice (<c>BillingRules.IsOverdue</c>), whatever their status.</summary>
    Debtor,
}

/// <summary>The audience rule (pure): the admin API picks recipients with it.</summary>
public static class BroadcastAudiences
{
    private static readonly CookStatus[] Working = [CookStatus.Trial, CookStatus.Active, CookStatus.PastDue];

    /// <summary>The statuses an audience is limited to; null: the audience does not look at the status (debtors).</summary>
    public static IReadOnlyList<CookStatus>? Statuses(BroadcastAudience audience) => audience switch
    {
        BroadcastAudience.All => Working,
        BroadcastAudience.Active => [CookStatus.Active],
        BroadcastAudience.Trial => [CookStatus.Trial],
        BroadcastAudience.Debtor => null,
        _ => throw new ArgumentOutOfRangeException(nameof(audience), audience, null),
    };

    public static bool Includes(BroadcastAudience audience, CookStatus status, bool hasOverdueInvoice) =>
        Statuses(audience) is { } statuses ? statuses.Contains(status) : hasOverdueInvoice;
}
