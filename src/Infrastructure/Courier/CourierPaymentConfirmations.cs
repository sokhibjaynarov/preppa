using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Preppa.Domain.Analytics;
using Preppa.Domain.Finance;
using Preppa.Domain.Orders;
using Preppa.Domain.Platform;
using Preppa.Infrastructure.Audit;
using Preppa.Infrastructure.Orders;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Infrastructure.Courier;

public enum CourierConfirmError
{
    /// <summary>No pending courier payment with this id (rejected, dropped with its order, another cook's).</summary>
    NotFound,

    /// <summary>The order now owes less than the courier entered (<see cref="CourierConfirmResult.MaxAmount"/>).</summary>
    ExceedsDebt,

    /// <summary>Already confirmed: it can no longer be rejected.</summary>
    AlreadyConfirmed,

    /// <summary>
    /// The amount the cook saw is not the payment's (<see cref="CourierConfirmResult.Amount"/>): the courier corrected it,
    /// or, in a list, the payment is gone or on another link.
    /// </summary>
    AmountChanged,
}

/// <param name="Amount">With <see cref="CourierConfirmError.AmountChanged"/>: the payment's amount now, null when it is gone.</param>
public sealed record CourierConfirmResult(long PaymentId, CourierConfirmError? Error = null, long? MaxAmount = null, long? Amount = null);

/// <summary>A courier's payment as the cook saw it.</summary>
public sealed record SeenCourierPayment(long Id, long Amount);

/// <summary>
/// The cook takes the cash from the courier and confirms it (SPEC "Kuryer" 6, step 13 decision 12): as entered, or
/// rejects it. Confirming in one transaction: the payment confirmed, one <c>payment</c> ledger entry on its order, the
/// order paid when that settles it, an <c>audit_log</c> row and a <c>payment_marked</c> event. If the order now owes less
/// (the cook recorded another payment, the order shrank) nothing is written: the cook rejects it instead. Nor when the
/// courier corrected the sum after the cook saw it. Rejecting deletes the pending row (the audit row keeps it). Takes
/// <see cref="CustomerLock"/>, then the order and payment.
/// </summary>
public sealed class CourierPaymentConfirmations(PreppaDbContext db, TimeProvider clock)
{
    private long CookId => db.CurrentCookId ?? throw new InvalidOperationException("Courier payments need the cook's tenant.");

    /// <param name="actor">The cook, or an owner acting as the cook (step 14: the audit row names the owner and the session's reason).</param>
    /// <param name="amount">What the cook saw; null: not checked (an app opened before the amount was sent).</param>
    public async Task<CourierConfirmResult> ConfirmAsync(long paymentId, AuditActor actor, CancellationToken cancellationToken, long? amount = null)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var cookId = CookId;
        var found = await db.Payments.AsNoTracking().Where(row => row.Id == paymentId && row.CourierLinkId != null && row.OrderId != null)
            .Select(row => new { row.CookCustomerId, row.OrderId })
            .FirstOrDefaultAsync(cancellationToken);
        if (found is null)
        {
            return new CourierConfirmResult(paymentId, CourierConfirmError.NotFound);
        }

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

        var result = await ConfirmLockedAsync(payment, amount, actor, cancellationToken);
        if (result.Error is null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return result;
    }

    /// <summary>
    /// "Hammasini tasdiqlash" for the payments the cook saw on one link: all of them in one transaction, or none when one
    /// changed, is gone or is more than its order still owes (the first such payment is returned). A payment the courier
    /// entered meanwhile is not in the list and stays pending. Null: all confirmed (one confirmed already counts).
    /// </summary>
    public async Task<CourierConfirmResult?> ConfirmListedAsync(
        long linkId, IReadOnlyList<SeenCourierPayment> payments, AuditActor actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(payments);
        ArgumentNullException.ThrowIfNull(actor);
        var cookId = CookId;
        var ids = payments.Select(payment => payment.Id).Distinct().ToArray();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var found = await db.Payments.AsNoTracking().Where(row => ids.Contains(row.Id) && row.CourierLinkId == linkId && row.OrderId != null)
            .Select(row => new { row.CookCustomerId, OrderId = row.OrderId!.Value })
            .ToListAsync(cancellationToken);
        await CustomerLock.TakeAsync(db, found.Select(row => row.CookCustomerId), cancellationToken);
        var orderIds = found.Select(row => row.OrderId).ToArray();
        await db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM orders WHERE id = ANY({orderIds}) AND cook_id = {cookId} ORDER BY id FOR UPDATE", cancellationToken);
        await db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM payments WHERE id = ANY({ids}) AND cook_id = {cookId} AND courier_link_id = {linkId} ORDER BY id FOR UPDATE", cancellationToken);
        var locked = await db.Payments.Where(row => ids.Contains(row.Id) && row.CourierLinkId == linkId && row.OrderId != null)
            .ToDictionaryAsync(row => row.Id, cancellationToken);
        foreach (var seen in payments.OrderBy(payment => payment.Id))
        {
            var result = locked.TryGetValue(seen.Id, out var payment)
                ? await ConfirmLockedAsync(payment, seen.Amount, actor, cancellationToken)
                : new CourierConfirmResult(seen.Id, CourierConfirmError.AmountChanged);
            if (result.Error is not null)
            {
                db.ChangeTracker.Clear(); // the payments before it are rolled back
                return result;
            }
        }

        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    /// <summary>
    /// Confirms a payment whose customer, order and row are locked in the caller's transaction, which then commits, or
    /// rolls back on a refusal.
    /// </summary>
    private async Task<CourierConfirmResult> ConfirmLockedAsync(Payment payment, long? amount, AuditActor actor, CancellationToken cancellationToken)
    {
        if (amount is { } seen && seen != payment.Amount)
        {
            return new CourierConfirmResult(payment.Id, CourierConfirmError.AmountChanged, Amount: payment.Amount);
        }

        if (payment.Status == PaymentStatus.Confirmed)
        {
            return new CourierConfirmResult(payment.Id);
        }

        var cookId = CookId;
        var orderId = payment.OrderId!.Value;
        var order = await db.Orders.FirstAsync(row => row.Id == orderId, cancellationToken);
        var debt = await CustomerDebt.ComputeAsync(db, payment.CookCustomerId, cancellationToken);
        var remaining = OrderDue.Remaining(order, await OrderLedger.PaidAsync(db, orderId, cancellationToken));
        var max = Math.Max(0, Math.Min(remaining, -debt.LedgerBalance));
        if (payment.Amount > max)
        {
            return new CourierConfirmResult(payment.Id, CourierConfirmError.ExceedsDebt, max);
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
            CreatedAt = clock.GetUtcNow(),
        });
        db.Events.Add(new AnalyticsEvent
        {
            CookId = cookId,
            UserId = actor.UserId,
            Type = EventType.PaymentMarked,
            Payload = new JsonObject { ["payment_id"] = payment.Id, ["amount"] = payment.Amount, ["order_id"] = orderId }.ToJsonString(),
        });
        await db.SaveChangesAsync(cancellationToken);
        return new CourierConfirmResult(payment.Id);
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

    /// <summary>
    /// Whatever is pending on the link now, each payment on its own (one refusal leaves the rest): for an app opened before
    /// the list was sent (<see cref="ConfirmListedAsync"/>).
    /// </summary>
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
