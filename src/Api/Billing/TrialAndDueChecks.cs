using Microsoft.EntityFrameworkCore;
using Preppa.Api.Deadlines;
using Preppa.Api.Telegram;
using Preppa.Api.Telegram.Platform;
using Preppa.Domain;
using Preppa.Domain.Analytics;
using Preppa.Domain.Cooks;
using Preppa.Domain.Finance;
using Preppa.Domain.Platform;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Api.Billing;

/// <summary>
/// TrialAndDueChecks (SPEC "Background job'lar"; plan decisions 6–8, 12), per working cook (trial, active, past_due;
/// suspended and churned are the owner's) in its own transaction with the cook row locked (as the owner's edit and
/// GenerateInvoices lock it), so the status read is fresh and a transition happens once:
/// <list type="number">
/// <item>trial ending within 3 days: one cook reminder per trial end date; trial over: one owner alert per end date
/// (the status stays, decision 8);</item>
/// <item>a pending invoice 7 days past due: trial/active → past_due (System audit), the cook and the owners hear;</item>
/// <item>"muddati o'tdi" for each pending invoice past due: on the due day, then weekly
/// (<see cref="BillingRules.OverdueAlertKey"/>), to the cook and the owners; the past_due message stands for its week;</item>
/// <item>30 days without activity (<see cref="BillingRules.LastActivity"/>), and since an owner brought the cook back by
/// hand: → churned, the owners hear.</item>
/// </list>
/// Each message carries an <c>alert_key</c>, so a second run (or a parallel one) sends nothing new. A cook whose check
/// fails does not stop the others: the run ends as failed (Monitoring page) and the next day's run is the retry.
/// </summary>
public sealed class TrialAndDueChecks(IServiceScopeFactory scopes, ILogger<TrialAndDueChecks> logger)
{
    private static readonly CookStatus[] Working = [CookStatus.Trial, CookStatus.Active, CookStatus.PastDue];

    /// <param name="onlyCookIds">Only these cooks (tests); null: every working cook.</param>
    /// <exception cref="CookChecksFailedException">Some cook's check failed; every other cook is checked.</exception>
    public async Task RunOnceAsync(DateTimeOffset now, IReadOnlyCollection<long>? onlyCookIds, CancellationToken cancellationToken)
    {
        var ids = onlyCookIds?.ToList();
        List<long> cooks;
        await using (var scope = scopes.CreateAsyncScope())
        {
            cooks = await scope.ServiceProvider.GetRequiredService<PreppaDbContext>().Cooks.IgnoreQueryFilters([TenantFilter.Name])
                // A cook not handed over yet has no trial running and is not billed (cook handover spec §4).
                .Where(cook => (ids == null || ids.Contains(cook.Id)) && Working.Contains(cook.Status) && cook.OwnerUserId != null)
                .OrderBy(cook => cook.Id)
                .Select(cook => cook.Id)
                .ToListAsync(cancellationToken);
        }

        var failed = new List<long>();
        foreach (var cookId in cooks)
        {
            try
            {
                await CheckAsync(cookId, now, cancellationToken);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                failed.Add(cookId);
                logger.LogError(exception, "TrialAndDueChecks for cook {CookId} failed.", cookId);
            }
        }

        logger.LogInformation("TrialAndDueChecks: {Cooks} working cooks checked, {Failed} failed.", cooks.Count, failed.Count);
        if (failed.Count > 0)
        {
            throw new CookChecksFailedException(failed);
        }
    }

    private async Task CheckAsync(long cookId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<PreppaDbContext>();
        var alerts = services.GetRequiredService<PlatformAlerts>();
        var texts = services.GetRequiredService<BotTexts>();
        var messages = services.GetRequiredService<BillingMessages>();
        var payLinks = services.GetRequiredService<Online.InvoicePayLinks>();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        await db.Database.ExecuteSqlAsync($"SELECT id FROM cooks WHERE id = {cookId} FOR UPDATE", cancellationToken);
        var cook = await db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).SingleAsync(row => row.Id == cookId, cancellationToken);
        if (!Working.Contains(cook.Status) || cook.OwnerUserId is null)
        {
            return; // the owner suspended or closed it since the list was read
        }

        var recipient = await alerts.CookOwnerAsync(cookId, cancellationToken);
        // Keys queued earlier (committed outbox rows) or in this transaction (not saved yet).
        var queued = new HashSet<string>();
        async Task<bool> FirstAsync(string key) =>
            !queued.Contains(key) && !await db.OutboxMessages.AnyAsync(message => message.AlertKey == key, cancellationToken) && queued.Add(key);

        async Task OwnersOnceAsync(string key, string template, Func<Language, (string Name, string Value)[]> values)
        {
            if (await FirstAsync(key))
            {
                await alerts.NotifyOwnersOnceAsync(key, template, values, cancellationToken);
            }
        }

        // 1. Trial.
        if (cook.Status == CookStatus.Trial && cook.TrialEndsAt is { } trialEndsAt)
        {
            var date = CookNotifications.Date(TashkentTime.Today(trialEndsAt));
            var endingKey = BillingRules.TrialEndingKey(cookId, trialEndsAt);
            if (recipient is not null && BillingRules.TrialEndingSoon(trialEndsAt, now) && await FirstAsync(endingKey))
            {
                alerts.SendKeyed(
                    recipient.TelegramUserId,
                    await texts.GetAsync("bot.trial_ending", recipient.Language, null, cancellationToken, ("date", date)),
                    endingKey);
            }

            if (now >= trialEndsAt)
            {
                await OwnersOnceAsync(BillingRules.TrialEndedKey(cookId, trialEndsAt), "owner.trial_ended", _ => [("cook", cook.DisplayName), ("date", date)]);
            }
        }

        var overdue = await db.Invoices.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .Where(invoice => invoice.CookId == cookId && invoice.Status == InvoiceStatus.Pending && invoice.DueAt <= now)
            .OrderBy(invoice => invoice.DueAt)
            .ThenBy(invoice => invoice.Id)
            .ToListAsync(cancellationToken);

        // 2. past_due: the oldest invoice 7 days past due; its message stands for that invoice's "muddati o'tdi" week.
        if (cook.Status is CookStatus.Trial or CookStatus.Active
            && overdue.FirstOrDefault(invoice => BillingRules.IsPastDue(invoice.DueAt, now)) is { } late)
        {
            Move(db, cook, CookStatus.PastDue, "invoice_overdue");
            var key = BillingRules.OverdueAlertKey(late.Id, late.DueAt, now)!;
            if (recipient is not null && await FirstAsync(key))
            {
                alerts.SendKeyed(
                    recipient.TelegramUserId, await messages.PastDueAsync(late, recipient.Language, cancellationToken), key,
                    InvoiceGenerator.UndeliveredAlert(late, cook.DisplayName), payLinks.Markup(late));
            }

            await OwnersOnceAsync(OwnerKey(key), "owner.cook_past_due", language => OwnerValues(cook, late, language));
        }

        // 3. "Muddati o'tdi": on the due day, then weekly, to the cook and the owners.
        foreach (var invoice in overdue)
        {
            var key = BillingRules.OverdueAlertKey(invoice.Id, invoice.DueAt, now)!;
            if (recipient is not null && await FirstAsync(key))
            {
                alerts.SendKeyed(
                    recipient.TelegramUserId, await messages.OverdueAsync(invoice, recipient.Language, cancellationToken), key,
                    InvoiceGenerator.UndeliveredAlert(invoice, cook.DisplayName), payLinks.Markup(invoice));
            }

            await OwnersOnceAsync(OwnerKey(key), "owner.invoice_overdue", language => OwnerValues(cook, invoice, language));
        }

        // 4. churned: 30 days without activity.
        var lastMenu = await db.Events.IgnoreQueryFilters([TenantFilter.Name])
            .Where(e => e.CookId == cookId && e.Type == EventType.MenuPublished)
            .MaxAsync(e => (DateTimeOffset?)e.CreatedAt, cancellationToken);
        var lastActivity = BillingRules.LastActivity(cook.LastActiveAt, lastMenu, cook.CreatedAt);
        if (BillingRules.IsChurned(lastActivity, await BroughtBackAtAsync(db, cookId, cancellationToken), now))
        {
            Move(db, cook, CookStatus.Churned, "inactive");
            await alerts.NotifyOwnersAsync("owner.cook_churned", null, cancellationToken, ("cook", cook.DisplayName));
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        services.GetRequiredService<AfterCommit>().Run();
    }

    /// <summary>
    /// When an owner last made the cook work again by hand, in the card or with "Blokdan chiqarish"; null: never. Only the
    /// audit knows it: <c>last_active_at</c> is the cook's own.
    /// </summary>
    private static Task<DateTimeOffset?> BroughtBackAtAsync(PreppaDbContext db, long cookId, CancellationToken cancellationToken) =>
        db.Database.SqlQuery<DateTimeOffset?>($"""
            SELECT max(created_at) AS "Value" FROM audit_log
            WHERE cook_id = {cookId} AND action IN ('cook.update', 'cook.unblock')
                AND before ->> 'status' IN ('churned', 'suspended') AND after ->> 'status' IN ('trial', 'active', 'past_due')
            """).SingleAsync(cancellationToken);

    private static void Move(PreppaDbContext db, Cook cook, CookStatus to, string reason)
    {
        db.AuditLog.Add(InvoiceActions.StatusAudit(AuditActorType.System, null, cook.Id, cook.Status, to, reason));
        cook.Status = to;
    }

    /// <summary>The owners' copy of a cook's event: its own key (alert_key is unique per chat, checked across chats).</summary>
    private static string OwnerKey(string key) => "owner-" + key;

    private static (string Name, string Value)[] OwnerValues(Cook cook, Invoice invoice, Language language) =>
        [("cook", cook.DisplayName), .. BillingMessages.Values(invoice, language)];
}

/// <summary>
/// Fails the Hangfire run after every other cook was checked. Names the cooks by id only: Hangfire keeps this text and
/// Sentry gets it.
/// </summary>
public sealed class CookChecksFailedException(IEnumerable<long> cookIds)
    : Exception($"TrialAndDueChecks: the check failed for cooks {string.Join(", ", cookIds)}.");

/// <summary>The recurring TrialAndDueChecks: daily at 09:00 Tashkent (04:00 UTC).</summary>
public sealed class TrialAndDueChecksJob(TrialAndDueChecks checks, TimeProvider time)
{
    public const string Id = "trial-and-due-checks";

    /// <summary>09:00 Asia/Tashkent (+05:00) is 04:00 UTC.</summary>
    public const string Cron = "0 4 * * *";

    [Hangfire.AutomaticRetry(Attempts = 0)] // the next day's run is the retry
    [Hangfire.DisableConcurrentExecution(timeoutInSeconds: 600)]
    public Task RunAsync(CancellationToken cancellationToken) => checks.RunOnceAsync(time.GetUtcNow(), null, cancellationToken);
}
