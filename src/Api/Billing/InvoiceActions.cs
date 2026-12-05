using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Telegram;
using Oshpazim.Api.Telegram.Platform;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Platform;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Conventions;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Api.Billing;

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
    OshpazimDbContext db, PlatformAlerts alerts, BillingMessages messages, AfterCommit afterCommit, TimeProvider time)
{
    public async Task<InvoiceActionResult> MarkPaidAsync(long id, PaymentMethod method, long actorUserId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (await LockAsync(id, cancellationToken) is not { } invoice)
        {
            return new(InvoiceActionOutcome.NotFound);
        }

        var now = time.GetUtcNow();
        var before = Snapshot(invoice);
        if (!await MoveAsync(id, InvoiceStatus.Paid, now, method, cancellationToken))
        {
            return new(InvoiceActionOutcome.Conflict);
        }

        invoice.Status = InvoiceStatus.Paid;
        invoice.PaidAt = now;
        invoice.Method = method;
        db.AuditLog.Add(Audit(actorUserId, invoice, "invoice.mark_paid", before, Snapshot(invoice)));
        var status = await RecoverAsync(invoice.CookId, actorUserId, now, firstPayment: true, cancellationToken);

        if (await alerts.CookOwnerAsync(invoice.CookId, cancellationToken) is { } owner)
        {
            alerts.SendText(owner.TelegramUserId, await messages.PaidAsync(invoice, owner.Language, cancellationToken));
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        afterCommit.Run();
        return new(InvoiceActionOutcome.Done, invoice, status);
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
        db.AuditLog.Add(Audit(actorUserId, invoice, "invoice.cancel", before, after));
        var status = await RecoverAsync(invoice.CookId, actorUserId, now, firstPayment: false, cancellationToken);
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
            InvoiceGenerator.UndeliveredAlert(invoice, owner.CookName));
        db.AuditLog.Add(Audit(actorUserId, invoice, "invoice.remind", null, JsonSerializer.Serialize(new { key })));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        afterCommit.Run();
        var status = await db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).Where(cook => cook.Id == invoice.CookId)
            .Select(cook => cook.Status).SingleAsync(cancellationToken);
        return new(InvoiceActionOutcome.Done, invoice, status);
    }

    /// <summary>
    /// After a payment or a cancellation: trial → active (payment only), past_due → active when no pending invoice is
    /// past its due time. Returns the cook's status. Caller holds the cook lock.
    /// </summary>
    private async Task<CookStatus> RecoverAsync(long cookId, long actorUserId, DateTimeOffset now, bool firstPayment, CancellationToken cancellationToken)
    {
        var cook = await db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).SingleAsync(row => row.Id == cookId, cancellationToken);
        var overdue = await db.Invoices.IgnoreQueryFilters([TenantFilter.Name])
            .AnyAsync(invoice => invoice.CookId == cookId && invoice.Status == InvoiceStatus.Pending && invoice.DueAt < now, cancellationToken);
        var next = cook.Status switch
        {
            CookStatus.Trial when firstPayment => CookStatus.Active,
            CookStatus.PastDue when !overdue => CookStatus.Active,
            _ => cook.Status,
        };
        if (next != cook.Status)
        {
            db.AuditLog.Add(StatusAudit(AuditActorType.Owner, actorUserId, cookId, cook.Status, next, firstPayment ? "invoice_paid" : "invoice_cancelled"));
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

    private async Task<bool> MoveAsync(long id, InvoiceStatus status, DateTimeOffset? paidAt, PaymentMethod? method, CancellationToken cancellationToken) =>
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

    private static AuditLogEntry Audit(long actorUserId, Invoice invoice, string action, string? before, string after) => new()
    {
        ActorType = AuditActorType.Owner,
        ActorUserId = actorUserId,
        CookId = invoice.CookId,
        Action = action,
        Entity = "invoice",
        EntityId = invoice.Id.ToString(CultureInfo.InvariantCulture),
        Before = before,
        After = after,
    };

    public static string Snapshot(Invoice invoice) => JsonSerializer.Serialize(new Dictionary<string, object?>
    {
        ["status"] = SnakeCaseEnum.ToSnakeCase(invoice.Status.ToString()),
        ["paid_at"] = invoice.PaidAt,
        ["method"] = invoice.Method is { } method ? SnakeCaseEnum.ToSnakeCase(method.ToString()) : null,
    });
}
