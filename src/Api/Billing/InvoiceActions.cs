using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Telegram;
using Preppa.Api.Telegram.Platform;
using Preppa.Domain.Cooks;
using Preppa.Domain.Finance;
using Preppa.Domain.Platform;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Conventions;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Api.Billing;

public enum InvoiceActionOutcome
{
    Done,
    NotFound,

    /// <summary>The invoice is not pending (paid or cancelled), or the reminder already went today.</summary>
    Conflict,
}

public sealed record InvoiceActionResult(InvoiceActionOutcome Outcome, Invoice? Invoice = null, CookStatus? CookStatus = null);

/// <summary>
/// The owner's invoice actions (plan decisions 6, 11, 12), each one transaction: the cook row is locked first (as
/// GenerateInvoices and the cook edit lock it), then the invoice moves out of <c>pending</c> by compare-and-set, so two
/// clicks change it once. "To'landi" takes the whole amount only (no partial payment, no credit); with it a trial
/// cook becomes active ("birinchi to'lovdan keyin"), and a past_due cook active again once nothing is overdue.
/// Suspended and churned stay as the owner set them. The cook hears through the platform bot.
/// </summary>
public sealed class InvoiceActions(
    PreppaDbContext db, PlatformAlerts alerts, BillingMessages messages, Online.InvoicePayLinks payLinks, AfterCommit afterCommit, TimeProvider time)
{
    public async Task<InvoiceActionResult> MarkPaidAsync(long id, InvoicePaymentMethod method, long actorUserId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (await LockAsync(id, cancellationToken) is not { } invoice)
        {
            return new(InvoiceActionOutcome.NotFound);
        }

        if (await ApplyPaidAsync(invoice, method, AuditActorType.Owner, actorUserId, "invoice.mark_paid", null, cancellationToken) is not { } status)
        {
            return new(InvoiceActionOutcome.Conflict);
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        afterCommit.Run();
        return new(InvoiceActionOutcome.Done, invoice, status);
    }

    /// <summary>
    /// The one way an invoice becomes paid: "To'landi" (owner) and a verified WLCM payment (system, step 19c). Runs in
    /// the caller's transaction, which holds the cook lock: compare-and-set from pending, audit <paramref name="action"/>
    /// (with <paramref name="auditExtra"/> in its after), status recovery, "to'lov qabul qilindi" to the cook. Null when
    /// the invoice is no longer pending (nothing written). The caller saves, commits and runs <see cref="AfterCommit"/>.
    /// </summary>
    public async Task<CookStatus?> ApplyPaidAsync(
        Invoice invoice,
        InvoicePaymentMethod method,
        AuditActorType actor,
        long? actorUserId,
        string action,
        IReadOnlyDictionary<string, object?>? auditExtra,
        CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var before = Snapshot(invoice);
        if (!await MoveAsync(invoice.Id, InvoiceStatus.Paid, now, method, cancellationToken))
        {
            return null;
        }

        invoice.Status = InvoiceStatus.Paid;
        invoice.PaidAt = now;
        invoice.Method = method;
        db.AuditLog.Add(Audit(actor, actorUserId, invoice, action, before, Snapshot(invoice, auditExtra)));
        var status = await RecoverAsync(invoice.CookId, actor, actorUserId, now, firstPayment: true, cancellationToken);

        if (await alerts.CookOwnerAsync(invoice.CookId, cancellationToken) is { } owner)
        {
            alerts.SendText(owner.TelegramUserId, await messages.PaidAsync(invoice, owner.Language, cancellationToken));
        }

        return status;
    }

    public async Task<InvoiceActionResult> CancelAsync(long id, string reason, long actorUserId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (await LockAsync(id, cancellationToken) is not { } invoice)
        {
            return new(InvoiceActionOutcome.NotFound);
        }

        var now = time.GetUtcNow();
        var before = Snapshot(invoice);
        if (!await MoveAsync(id, InvoiceStatus.Cancelled, null, null, cancellationToken))
        {
            return new(InvoiceActionOutcome.Conflict);
        }

        invoice.Status = InvoiceStatus.Cancelled;
        var after = JsonSerializer.Serialize(new Dictionary<string, object?> { ["status"] = "cancelled", ["reason"] = reason });
        db.AuditLog.Add(Audit(AuditActorType.Owner, actorUserId, invoice, "invoice.cancel", before, after));
        var status = await RecoverAsync(invoice.CookId, AuditActorType.Owner, actorUserId, now, firstPayment: false, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new(InvoiceActionOutcome.Done, invoice, status);
    }

    /// <summary>The owner's reminder: pending only, one per invoice and Tashkent day (<see cref="BillingRules.ReminderKey"/>).</summary>
    public async Task<InvoiceActionResult> RemindAsync(long id, long actorUserId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (await LockAsync(id, cancellationToken, forUpdate: true) is not { } invoice)
        {
            return new(InvoiceActionOutcome.NotFound);
        }

        var key = BillingRules.ReminderKey(id, time.GetUtcNow());
        if (invoice.Status != InvoiceStatus.Pending
            || await db.OutboxMessages.AnyAsync(message => message.AlertKey == key, cancellationToken)
            || await alerts.CookOwnerAsync(invoice.CookId, cancellationToken) is not { } owner)
        {
            return new(InvoiceActionOutcome.Conflict);
        }

        alerts.SendKeyed(
            owner.TelegramUserId, await messages.ReminderAsync(invoice, owner.Language, cancellationToken), key,
            InvoiceGenerator.UndeliveredAlert(invoice, owner.CookName), payLinks.Markup(invoice.Id));
        db.AuditLog.Add(Audit(AuditActorType.Owner, actorUserId, invoice, "invoice.remind", null, JsonSerializer.Serialize(new { key })));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        afterCommit.Run();
        var status = await db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).Where(cook => cook.Id == invoice.CookId)
            .Select(cook => cook.Status).SingleAsync(cancellationToken);
        return new(InvoiceActionOutcome.Done, invoice, status);
    }

    /// <summary>
    /// After a payment or a cancellation: <see cref="CookStatusRecovery.Next"/> (trial → active on payment only, past_due →
    /// active when no pending invoice is past its due time). Returns the cook's status. Caller holds the cook lock.
    /// </summary>
    private async Task<CookStatus> RecoverAsync(
        long cookId, AuditActorType actor, long? actorUserId, DateTimeOffset now, bool firstPayment, CancellationToken cancellationToken)
    {
        var cook = await db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).SingleAsync(row => row.Id == cookId, cancellationToken);
        var overdue = await CookStatusRecovery.HasOverdueAsync(db, cookId, now, cancellationToken);
        var next = CookStatusRecovery.Next(cook.Status, paid: firstPayment, overdue);
        if (next != cook.Status)
        {
            db.AuditLog.Add(StatusAudit(actor, actorUserId, cookId, cook.Status, next, firstPayment ? "invoice_paid" : "invoice_cancelled"));
            cook.Status = next;
        }

        return next;
    }

    /// <summary>Locks the cook (FOR UPDATE) and then reads the invoice; null when there is none.</summary>
    private async Task<Invoice?> LockAsync(long id, CancellationToken cancellationToken, bool forUpdate = false)
    {
        var cookId = await db.Invoices.IgnoreQueryFilters([TenantFilter.Name]).Where(invoice => invoice.Id == id)
            .Select(invoice => (long?)invoice.CookId).SingleOrDefaultAsync(cancellationToken);
        if (cookId is null)
        {
            return null;
        }

        await db.Database.ExecuteSqlAsync($"SELECT id FROM cooks WHERE id = {cookId} FOR UPDATE", cancellationToken);
        if (forUpdate)
        {
            await db.Database.ExecuteSqlAsync($"SELECT id FROM invoices WHERE id = {id} FOR UPDATE", cancellationToken);
        }

        return await db.Invoices.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking().SingleAsync(invoice => invoice.Id == id, cancellationToken);
    }

    private async Task<bool> MoveAsync(long id, InvoiceStatus status, DateTimeOffset? paidAt, InvoicePaymentMethod? method, CancellationToken cancellationToken) =>
        await db.Invoices.IgnoreQueryFilters([TenantFilter.Name])
            .Where(invoice => invoice.Id == id && invoice.Status == InvoiceStatus.Pending)
            .ExecuteUpdateAsync(
                set => set.SetProperty(invoice => invoice.Status, status)
                    .SetProperty(invoice => invoice.PaidAt, paidAt)
                    .SetProperty(invoice => invoice.Method, method),
                cancellationToken) == 1;

    public static AuditLogEntry StatusAudit(AuditActorType actor, long? actorUserId, long cookId, CookStatus from, CookStatus to, string reason) => new()
    {
        ActorType = actor,
        ActorUserId = actorUserId,
        CookId = cookId,
        Action = "cook.status_auto",
        Entity = "cooks",
        EntityId = cookId.ToString(CultureInfo.InvariantCulture),
        Before = JsonSerializer.Serialize(new { status = SnakeCaseEnum.ToSnakeCase(from.ToString()) }),
        After = JsonSerializer.Serialize(new { status = SnakeCaseEnum.ToSnakeCase(to.ToString()), reason }),
    };

    private static AuditLogEntry Audit(AuditActorType actor, long? actorUserId, Invoice invoice, string action, string? before, string after) => new()
    {
        ActorType = actor,
        ActorUserId = actorUserId,
        CookId = invoice.CookId,
        Action = action,
        Entity = "invoice",
        EntityId = invoice.Id.ToString(CultureInfo.InvariantCulture),
        Before = before,
        After = after,
    };

    public static string Snapshot(Invoice invoice, IReadOnlyDictionary<string, object?>? extra = null)
    {
        var values = new Dictionary<string, object?>
        {
            ["status"] = SnakeCaseEnum.ToSnakeCase(invoice.Status.ToString()),
            ["paid_at"] = invoice.PaidAt,
            ["method"] = invoice.Method is { } method ? SnakeCaseEnum.ToSnakeCase(method.ToString()) : null,
        };
        foreach (var (key, value) in extra ?? new Dictionary<string, object?>())
        {
            values[key] = value;
        }

        return JsonSerializer.Serialize(values);
    }
}
