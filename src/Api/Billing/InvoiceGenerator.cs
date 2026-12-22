using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Owner;
using Preppa.Api.Telegram;
using Preppa.Api.Telegram.Outbox;
using Preppa.Api.Telegram.Platform;
using Preppa.Domain;
using Preppa.Domain.Cooks;
using Preppa.Domain.Finance;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;
using Preppa.Domain.Platform;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Api.Billing;

/// <summary>
/// GenerateInvoices (SPEC "Background job'lar"; plan decisions 2–4, 9, 14): for the previous Tashkent month, one invoice
/// per billable cook (<see cref="BillingRules.IsBillable"/>), amount = monthly + per-order × the month's orders (not
/// cancelled, menu open/closed/delivered, by menu date — the stats view's rule), kept with what it was made of. The
/// insert is <c>ON CONFLICT (cook_id, period_start) DO NOTHING</c>, and the cook's message (platform bot, with the
/// platform card) is queued in the same transaction only when the row was really created: running twice, late or on
/// two instances at once creates one invoice and one message. A 0 so'm invoice is not created. A cook whose invoice
/// fails does not stop the others: the owners hear of it and the run ends as failed.
/// </summary>
public sealed class InvoiceGenerator(IServiceScopeFactory scopes, ILogger<InvoiceGenerator> logger)
{
    private static readonly MenuStatus[] BilledMenus = [MenuStatus.Open, MenuStatus.Closed, MenuStatus.Delivered];

    /// <summary>The audit action of a handover's acceptance (<c>CookRegistration.AcceptHandoverAsync</c>).</summary>
    private const string HandoverAccepted = "cook.handover_accepted";

    /// <summary>The job runs once a day; this is for runs started by hand while the cause is looked for.</summary>
    private static readonly TimeSpan FailureAlertInterval = TimeSpan.FromHours(6);

    /// <param name="onlyCookIds">Only these cooks, owner alerts under keys of their own (tests); null: every cook.</param>
    /// <returns>The ids of the invoices created now.</returns>
    /// <exception cref="InvoicesFailedException">Some cook's invoice failed; everything else of the run is done.</exception>
    public async Task<IReadOnlyList<long>> RunAsync(DateTimeOffset now, IReadOnlyCollection<long>? onlyCookIds, CancellationToken cancellationToken)
    {
        var period = BillingPeriod.Previous(now);
        var scopeKey = onlyCookIds is null ? "" : ":" + string.Join(',', onlyCookIds.Order());
        var ids = onlyCookIds?.ToList();
        List<Candidate> cooks;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
            cooks = await db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
                .Where(cook => (ids == null || ids.Contains(cook.Id))
                    && cook.OwnerUserId != null // a cook not handed over yet is not billed (cook handover spec §4)
                    && (cook.Status == CookStatus.Trial || cook.Status == CookStatus.Active || cook.Status == CookStatus.PastDue))
                .OrderBy(cook => cook.Id)
                .Select(cook => new Candidate(cook.Id, cook.DisplayName, cook.Status, cook.PlanId, cook.TrialEndsAt, cook.CreatedAt))
                .ToListAsync(cancellationToken);
        }

        var created = new List<long>();
        var failed = new List<Candidate>();
        foreach (var cook in cooks.Where(cook => BillingRules.IsBillable(cook.Status, cook.PlanId, cook.TrialEndsAt, cook.CreatedAt, period)))
        {
            try
            {
                if (await GenerateAsync(cook.Id, period, now, cancellationToken) is { } id)
                {
                    created.Add(id);
                }
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogError(exception, "GenerateInvoices for cook {CookId} failed.", cook.Id);
                failed.Add(cook);
            }
        }

        // Cooks that would be billed but have no plan: no price, so no invoice (decision 9); the owner hears once a month.
        var withoutPlan = cooks
            .Where(cook => cook.PlanId is null && BillingRules.IsBillable(cook.Status, 0, cook.TrialEndsAt, cook.CreatedAt, period))
            .Select(cook => cook.Name)
            .ToList();
        var periodText = BillingMessages.Period(period.Start, period.End);
        if (withoutPlan.Count > 0)
        {
            await NotifyOwnersOnceAsync(
                $"cooks-without-plan:{period.Key}{scopeKey}", "owner.cooks_without_plan", cancellationToken,
                ("period", periodText), ("cooks", string.Join(", ", withoutPlan)));
        }

        if (created.Count > 0)
        {
            await using var scope = scopes.CreateAsyncScope();
            if (await BillingSettings.PaymentDetailsAsync(scope.ServiceProvider.GetRequiredService<PreppaDbContext>(), cancellationToken) is null)
            {
                await NotifyOwnersOnceAsync($"payment-details-missing:{period.Key}{scopeKey}", "owner.payment_details_missing", cancellationToken);
            }
        }

        logger.LogInformation(
            "GenerateInvoices {Period}: {Created} invoices created of {Cooks} working cooks, {Failed} failed.",
            period.Key, created.Count, cooks.Count, failed.Count);
        if (failed.Count > 0)
        {
            // Never quietly: a cook that fails every day until the month is over would not be billed for it at all.
            await using var scope = scopes.CreateAsyncScope();
            await ThrottledOwnerAlert.SendAsync(
                scope.ServiceProvider, "invoices:failed" + scopeKey, FailureAlertInterval, "owner.invoice_failed", null, cancellationToken,
                ("cooks", FailedNames([.. failed.Select(cook => cook.Name)])), ("month", periodText));
            throw new InvoicesFailedException(period.Key, failed.Select(cook => cook.Id));
        }

        return created;
    }

    private async Task<long?> GenerateAsync(long cookId, BillingPeriod period, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<PreppaDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // The cook row first (FOR UPDATE), as the owner's edits and "to'landi" take it: fresh status and plan.
        await db.Database.ExecuteSqlAsync($"SELECT id FROM cooks WHERE id = {cookId} FOR UPDATE", cancellationToken);
        var cook = await db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .Where(row => row.Id == cookId)
            .Select(row => new { row.Status, row.PlanId, row.TrialEndsAt, row.CreatedAt, HasOwner = row.OwnerUserId != null })
            .SingleAsync(cancellationToken);
        if (!cook.HasOwner || !BillingRules.IsBillable(cook.Status, cook.PlanId, cook.TrialEndsAt, cook.CreatedAt, period))
        {
            return null;
        }

        // A handed-over cook's owner pays from the Tashkent day they took it (cook handover PR3): not for the admin's
        // preparation, not for an earlier owner's orders. A period that ended before that day is not theirs at all.
        var ownerSince = await db.AuditLog.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .Where(entry => entry.CookId == cookId && entry.Action == HandoverAccepted)
            .OrderByDescending(entry => entry.CreatedAt)
            .Select(entry => (DateTimeOffset?)entry.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        var from = period.Start;
        if (ownerSince is { } since && TashkentTime.Today(since) > from)
        {
            from = TashkentTime.Today(since);
        }

        if (from >= period.End)
        {
            return null;
        }

        var plan = await db.Plans.AsNoTracking().SingleAsync(row => row.Id == cook.PlanId, cancellationToken);
        var menus = db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name])
            .Where(menu => menu.CookId == cookId && menu.Date >= from && menu.Date < period.End && BilledMenus.Contains(menu.Status))
            .Select(menu => menu.Id);
        long orders = await db.Orders.IgnoreQueryFilters([TenantFilter.Name])
            .CountAsync(order => order.CookId == cookId && order.Status != OrderStatus.Cancelled && menus.Contains(order.MenuId), cancellationToken);
        var amount = InvoiceAmount.Of(plan.MonthlyPrice, plan.PerOrderPrice, orders);
        if (amount == 0)
        {
            return null;
        }

        var dueAt = BillingRules.DueAt(now, await BillingSettings.DueDaysAsync(db, cancellationToken));
        var inserted = await db.Database.SqlQuery<long>($"""
            INSERT INTO invoices (cook_id, period_start, period_end, amount, plan_id, monthly_price, per_order_price, order_count, status, due_at, created_at)
            VALUES ({cookId}, {period.Start}, {period.End}, {amount}, {plan.Id}, {plan.MonthlyPrice}, {plan.PerOrderPrice}, {orders}, 'pending', {dueAt}, {now})
            ON CONFLICT (cook_id, period_start) DO NOTHING
            RETURNING id AS "Value"
            """).ToListAsync(cancellationToken);
        if (inserted.Count == 0)
        {
            return null; // already billed (an earlier or a parallel run)
        }

        var invoice = new Invoice
        {
            Id = inserted[0],
            CookId = cookId,
            PeriodStart = period.Start,
            PeriodEnd = period.End,
            Amount = amount,
            PlanId = plan.Id,
            MonthlyPrice = plan.MonthlyPrice,
            PerOrderPrice = plan.PerOrderPrice,
            OrderCount = orders,
            DueAt = dueAt,
            CreatedAt = now,
        };
        db.AuditLog.Add(new AuditLogEntry
        {
            ActorType = AuditActorType.System,
            CookId = cookId,
            Action = "invoice.generate",
            Entity = "invoice",
            EntityId = invoice.Id.ToString(CultureInfo.InvariantCulture),
            After = JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["period_start"] = invoice.PeriodStart,
                ["amount"] = invoice.Amount,
                ["plan_id"] = invoice.PlanId,
                ["monthly_price"] = invoice.MonthlyPrice,
                ["per_order_price"] = invoice.PerOrderPrice,
                ["order_count"] = invoice.OrderCount,
                ["due_at"] = invoice.DueAt,
            }),
        });

        var alerts = services.GetRequiredService<PlatformAlerts>();
        if (await alerts.CookOwnerAsync(cookId, cancellationToken) is { } owner)
        {
            var text = await services.GetRequiredService<BillingMessages>().IssuedAsync(invoice, owner.Language, cancellationToken);
            alerts.SendText(
                owner.TelegramUserId, text, services.GetRequiredService<Online.InvoicePayLinks>().Markup(invoice),
                UndeliveredAlert(invoice, owner.CookName));
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        services.GetRequiredService<AfterCommit>().Run();
        return invoice.Id;
    }

    /// <summary>Twenty names and the number of the rest: an error that hits every cook must still fit one message.</summary>
    public static string FailedNames(IReadOnlyList<string> cooks) =>
        string.Join(", ", cooks.Take(20)) + (cooks.Count > 20 ? $" +{cooks.Count - 20}" : "");

    /// <summary>If Telegram never takes a billing message (bot blocked), the owners hear of it once per invoice.</summary>
    public static OutboxFailureAlert UndeliveredAlert(Invoice invoice, string cookName) =>
        new("owner.invoice_undelivered", $"invoice-undelivered:{invoice.Id}",
            new Dictionary<string, string> { ["cook"] = cookName, ["period"] = BillingMessages.Period(invoice) });

    private async Task NotifyOwnersOnceAsync(string eventKey, string key, CancellationToken cancellationToken, params (string Name, string Value)[] values)
    {
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<PreppaDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtext({eventKey}))", cancellationToken);
        if (await services.GetRequiredService<PlatformAlerts>().NotifyOwnersOnceAsync(eventKey, key, cancellationToken, values))
        {
            await db.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        services.GetRequiredService<AfterCommit>().Run();
    }

    private sealed record Candidate(long Id, string Name, CookStatus Status, long? PlanId, DateTimeOffset? TrialEndsAt, DateTimeOffset CreatedAt);
}

/// <summary>
/// Fails the Hangfire run after every other cook was billed. Names the cooks by id only: Hangfire keeps this text and
/// Sentry gets it.
/// </summary>
public sealed class InvoicesFailedException(string period, IEnumerable<long> cookIds)
    : Exception($"GenerateInvoices {period}: no invoice because of an error for cooks {string.Join(", ", cookIds)}.");

/// <summary>The recurring GenerateInvoices: daily at 03:00 Tashkent (22:00 UTC), so a missed 1st is caught up.</summary>
public sealed class GenerateInvoicesJob(InvoiceGenerator generator, TimeProvider time)
{
    public const string Id = "generate-invoices";

    /// <summary>03:00 Asia/Tashkent (+05:00) is 22:00 UTC of the day before.</summary>
    public const string Cron = "0 22 * * *";

    [Hangfire.AutomaticRetry(Attempts = 0)] // the next day's run is the retry
    [Hangfire.DisableConcurrentExecution(timeoutInSeconds: 600)]
    public Task RunAsync(CancellationToken cancellationToken) => generator.RunAsync(time.GetUtcNow(), null, cancellationToken);
}
