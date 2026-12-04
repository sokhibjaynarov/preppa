using System.Globalization;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Telegram;
using Oshpazim.Api.Telegram.MenuPosts;
using Oshpazim.Api.Telegram.Platform;
using Oshpazim.Infrastructure.Menus;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Api.Deadlines;

/// <summary>
/// CloseDeadlines (SPEC "Background job'lar"), every minute: closes every open menu whose deadline has passed, each in
/// its own transaction and scope (<see cref="MenuCloser"/>: bonus, ledger, summary for the cook, <c>FOR UPDATE SKIP
/// LOCKED</c>, open → closed once). One menu's failure never stops the others: it is rolled back, logged as an error
/// (Sentry), counted in <c>close_failures</c> with <c>last_close_error</c>, and the third failure in a row alerts the
/// owners once. Closed menus wake the post updater, which turns their group posts into "Qabul yopildi".
/// </summary>
public sealed class CloseDeadlinesJob(IServiceScopeFactory scopes, MenuPostUpdateSignal postSignal, ILogger<CloseDeadlinesJob> logger)
{
    public const string Id = "close-deadlines";

    /// <summary>Consecutive failures after which the owners hear about a menu.</summary>
    public const int FailuresBeforeAlert = 3;

    [AutomaticRetry(Attempts = 0)] // the next minute's run is the retry
    public async Task RunAsync(CancellationToken cancellationToken) => await RunOnceAsync([], cancellationToken);

    /// <param name="onlyCookIds">Only these cooks' menus (tests share one database); empty: every cook.</param>
    public async Task<IReadOnlyList<CloseAttempt>> RunOnceAsync(IReadOnlyCollection<long> onlyCookIds, CancellationToken cancellationToken)
    {
        var attempts = new List<CloseAttempt>();
        while (!cancellationToken.IsCancellationRequested)
        {
            CloseAttempt? attempt;
            await using (var scope = scopes.CreateAsyncScope())
            {
                var services = scope.ServiceProvider;
                var notifications = services.GetRequiredService<CookNotifications>();
                attempt = await services.GetRequiredService<MenuCloser>().CloseNextDueAsync(
                    attempts.Select(previous => previous.MenuId).ToList(),
                    onlyCookIds,
                    (closed, ct) => notifications.SummaryAsync(closed.MenuId, closed.CookId, ct),
                    cancellationToken);
                if (attempt is null)
                {
                    break;
                }

                if (attempt.Closed is { } closed)
                {
                    services.GetRequiredService<AfterCommit>().Run();
                    logger.LogInformation(
                        "Menu {MenuId} of cook {CookId} closed: {Orders} orders, {Bonuses} bonuses, {Charges} ledger charges.",
                        closed.MenuId, closed.CookId, closed.Orders, closed.BonusApplications, closed.LedgerEntries);
                }
            }

            attempts.Add(attempt);
            if (attempt.Error is { } error)
            {
                await RecordFailureAsync(attempt, error, cancellationToken);
            }
        }

        if (attempts.Any(attempt => attempt.Closed is not null))
        {
            postSignal.Notify();
        }

        return attempts;
    }

    private async Task RecordFailureAsync(CloseAttempt attempt, Exception error, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var services = scope.ServiceProvider;
            var db = services.GetRequiredService<OshpazimDbContext>();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var failures = await services.GetRequiredService<MenuCloser>().RecordFailureAsync(attempt.MenuId, attempt.CookId, error, cancellationToken);
            logger.LogError(
                error,
                "Menu {MenuId} of cook {CookId} failed to close ({Failures} in a row).",
                attempt.MenuId, attempt.CookId, failures);
            if (failures == FailuresBeforeAlert)
            {
                var menu = await db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
                    .Where(row => row.Id == attempt.MenuId && row.CookId == attempt.CookId)
                    .Select(row => new { row.Date, row.LastCloseError })
                    .SingleAsync(cancellationToken);
                var cook = await db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
                    .Where(row => row.Id == attempt.CookId).Select(row => row.DisplayName).SingleAsync(cancellationToken);
                await services.GetRequiredService<PlatformAlerts>().NotifyOwnersAsync(
                    "owner.menu_close_failed",
                    null,
                    cancellationToken,
                    ("cook", cook),
                    ("date", menu.Date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)),
                    ("failures", FailuresBeforeAlert.ToString(CultureInfo.InvariantCulture)),
                    ("error", menu.LastCloseError ?? ""));
                await db.SaveChangesAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            services.GetRequiredService<AfterCommit>().Run();
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(exception, "Recording the close failure of menu {MenuId} failed.", attempt.MenuId);
        }
    }
}
