using Microsoft.EntityFrameworkCore;
using Preppa.Api.Owner;
using Preppa.Api.Telegram.Platform;
using Preppa.Domain.Cooks;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Api.Billing;

/// <summary>
/// A <c>churned</c> cook whose menu goes out works again, but nothing bills them: <see cref="InvoiceGenerator"/> and
/// <see cref="TrialAndDueChecks"/> skip that status, and only an owner takes a cook out of it (SPEC "Oshpaz holatlari").
/// So the owners hear of it.
/// </summary>
internal static class ChurnedCookAlert
{
    /// <summary>At most one message per cook in this time.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromDays(7);

    /// <summary>
    /// Queues the alert when the cook is churned. Called inside the transaction that publishes the menu, which holds the
    /// cook row, so the status cannot change meanwhile and a publish that is rolled back tells nobody.
    /// </summary>
    public static async Task QueueAsync(
        PreppaDbContext db, PlatformAlerts alerts, long cookId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var name = await db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
            .Where(cook => cook.Id == cookId && cook.Status == CookStatus.Churned)
            .Select(cook => cook.DisplayName)
            .SingleOrDefaultAsync(cancellationToken);
        if (name is not null && await AlertThrottles.TryTakeAsync(db, $"churned-cook-active:{cookId}", now, Interval, cancellationToken))
        {
            await alerts.NotifyOwnersAsync("owner.churned_cook_active", null, cancellationToken, ("cook", name));
        }
    }
}
