using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Analytics;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Orders;
using Oshpazim.Domain.Platform;
using Oshpazim.Infrastructure.Audit;
using Oshpazim.Infrastructure.Orders;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Infrastructure.Courier;

public enum CourierConfirmError
{
    /// <summary>No pending courier payment with this id (rejected, dropped with its order, another cook's).</summary>
    NotFound,

    /// <summary>The order now owes less than the courier entered (<see cref="CourierConfirmResult.MaxAmount"/>).</summary>
    ExceedsDebt,

    /// <summary>Already confirmed: it can no longer be rejected.</summary>
    AlreadyConfirmed,
}

public sealed record CourierConfirmResult(long PaymentId, CourierConfirmError? Error = null, long? MaxAmount = null);

/// <summary>
/// The cook takes the cash from the courier and confirms it (SPEC "Kuryer" 6, step 13 decision 12): as entered, or
/// rejects it. Confirming in one transaction: the payment confirmed, one <c>payment</c> ledger entry on its order, the
/// order paid when that settles it, an <c>audit_log</c> row and a <c>payment_marked</c> event. If the order now owes less
/// (the cook recorded another payment, the order shrank) nothing is written: the cook rejects it instead. Rejecting
/// deletes the pending row (the audit row keeps it). Takes <see cref="CustomerLock"/>, then the order and payment.
/// </summary>
public sealed class CourierPaymentConfirmations(OshpazimDbContext db, TimeProvider clock)
{
    private long CookId => db.CurrentCookId ?? throw new InvalidOperationException("Courier payments need the cook's tenant.");

    /// <param name="actor">The cook, or an owner acting as the cook (step 14: the audit row names the owner and the session's reason).</param>
    public async Task<CourierConfirmResult> ConfirmAsync(long paymentId, AuditActor actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var cookId = CookId;
        var found = await db.Payments.AsNoTracking().Where(row => row.Id == paymentId && row.CourierLinkId != null && row.OrderId != null)
            .Select(row => new { row.CookCustomerId, row.OrderId, row.Status })
            .FirstOrDefaultAsync(cancellationToken);
        if (found is null)
        {
            return new CourierConfirmResult(paymentId, CourierConfirmError.NotFound);
        }

        if (found.Status == PaymentStatus.Confirmed)
        {
            return new CourierConfirmResult(paymentId);
        }

        var now = clock.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await CustomerLock.TakeAsync(db, found.CookCustomerId, cancellationToken);
        var orderId = found.OrderId!.Value;
        await db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM orders WHERE id = {orderId} AND cook_id = {cookId} FOR UPDATE", cancellationToken);
        var payment = await LockPaymentAsync(paymentId, cancellationToken);
        if (payment is null)
        {
            return new CourierConfirmResult(paymentId, CourierConfirmError.NotFound);
        }

        if (payment.Status == PaymentStatus.Confirmed)
        {
            return new CourierConfirmResult(paymentId);
        }

        var order = await db.Orders.FirstAsync(row => row.Id == orderId, cancellationToken);
        var debt = await CustomerDebt.ComputeAsync(db, payment.CookCustomerId, null, cancellationToken);
        var remaining = order.Status == OrderStatus.Cancelled ? 0 : order.Total - await OrderLedger.PaidAsync(db, orderId, cancellationToken);
        var max = Math.Max(0, Math.Min(remaining, -debt.LedgerBalance));
        if (payment.Amount > max)
        {
            return new CourierConfirmResult(paymentId, CourierConfirmError.ExceedsDebt, max);
        }

        payment.Status = PaymentStatus.Confirmed;
        if (payment.Amount == remaining)
        {
            order.PaidStatus = PaidStatus.Paid;
        }

        db.LedgerEntries.Add(new LedgerEntry
        {
            CookId = cookId,
            CookCustomerId = payment.CookCustomerId,
            Type = LedgerEntryType.Payment,
            Amount = payment.Amount,
            OrderId = orderId,
            PaymentId = payment.Id,
            CreatedBy = actor.UserId,
        });
        db.AuditLog.Add(new AuditLogEntry
        {
            ActorType = actor.Type,
            ActorUserId = actor.UserId,
            CookId = cookId,
            ImpersonatingCookId = actor.ImpersonatingCookId,
            Reason = actor.Reason,
            Action = "courier_payment_confirmed",
            Entity = "payment",
            EntityId = payment.Id.ToString(CultureInfo.InvariantCulture),
            Before = new JsonObject { ["status"] = "pending", ["debt"] = debt.Total }.ToJsonString(),
            After = new JsonObject
            {
                ["status"] = "confirmed",
                ["debt"] = debt.Total - payment.Amount,
                ["amount"] = payment.Amount,
                ["order_id"] = orderId,
                ["courier_link_id"] = payment.CourierLinkId,
            }.ToJsonString(),
            CreatedAt = now,
        });
        db.Events.Add(new AnalyticsEvent
        {
            CookId = cookId,
            UserId = actor.UserId,
            Type = EventType.PaymentMarked,
            Payload = new JsonObject { ["payment_id"] = payment.Id, ["amount"] = payment.Amount, ["order_id"] = orderId }.ToJsonString(),
        });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new CourierConfirmResult(paymentId);
    }

    public async Task<CourierConfirmResult> RejectAsync(long paymentId, AuditActor actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var found = await db.Payments.AsNoTracking()
            .Where(row => row.Id == paymentId && row.CourierLinkId != null && row.OrderId != null)
            .Select(row => new { row.CookCustomerId, row.Status })
            .FirstOrDefaultAsync(cancellationToken);
        if (found is null)
        {
            return new CourierConfirmResult(paymentId, CourierConfirmError.NotFound);
        }

        if (found.Status == PaymentStatus.Confirmed)
        {
            return new CourierConfirmResult(paymentId, CourierConfirmError.AlreadyConfirmed);
        }

        // The same locks as confirming (customer, then the payment row), so a reject and a confirm never interleave:
        // a confirm that won keeps its payment, a reject that won leaves the confirm nothing to find.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await CustomerLock.TakeAsync(db, found.CookCustomerId, cancellationToken);
        var payment = await LockPaymentAsync(paymentId, cancellationToken);
        if (payment is null)
        {
            return new CourierConfirmResult(paymentId, CourierConfirmError.NotFound);
        }

        if (payment.Status == PaymentStatus.Confirmed)
        {
            return new CourierConfirmResult(paymentId, CourierConfirmError.AlreadyConfirmed);
        }

        db.Payments.Remove(payment);
        db.AuditLog.Add(Dropped(payment, actor, "courier_payment_rejected", clock.GetUtcNow()));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new CourierConfirmResult(paymentId);
    }

    private Task<Payment?> LockPaymentAsync(long paymentId, CancellationToken cancellationToken) =>
        db.Payments.FromSql($"SELECT * FROM payments WHERE id = {paymentId} FOR UPDATE")
            .Where(row => row.CourierLinkId != null && row.OrderId != null)
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>"Hammasini tasdiqlash": each pending payment of the link on its own (one refusal leaves the rest).</summary>
    public async Task<IReadOnlyList<CourierConfirmResult>> ConfirmAllAsync(long linkId, AuditActor actor, CancellationToken cancellationToken)
    {
        var ids = await db.Payments.Where(row => row.CourierLinkId == linkId && row.Status == PaymentStatus.Pending)
            .OrderBy(row => row.Id).Select(row => row.Id).ToListAsync(cancellationToken);
        var results = new List<CourierConfirmResult>();
        foreach (var id in ids)
        {
            results.Add(await ConfirmAsync(id, actor, cancellationToken));
            db.ChangeTracker.Clear();
        }

        return results;
    }

    /// <summary>
    /// An audit row for a pending payment that is gone (rejected, or dropped with its cancelled order); no
    /// <paramref name="actor"/>: the system.
    /// </summary>
    internal static AuditLogEntry Dropped(Payment payment, AuditActor? actor, string action, DateTimeOffset now) => new()
    {
        ActorType = actor?.Type ?? AuditActorType.System,
        ActorUserId = actor?.UserId,
        ImpersonatingCookId = actor?.ImpersonatingCookId,
        Reason = actor?.Reason,
        CookId = payment.CookId,
        Action = action,
        Entity = "payment",
        EntityId = payment.Id.ToString(CultureInfo.InvariantCulture),
        Before = new JsonObject
        {
            ["status"] = "pending",
            ["amount"] = payment.Amount,
            ["order_id"] = payment.OrderId,
            ["courier_link_id"] = payment.CourierLinkId,
        }.ToJsonString(),
        CreatedAt = now,
    };
}
