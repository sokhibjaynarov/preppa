using Microsoft.EntityFrameworkCore;
using Preppa.Domain.Finance;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;
using Preppa.Domain.Platform;
using Preppa.Infrastructure.Audit;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Infrastructure.Orders;

/// <summary>
/// The one place orders are cancelled, for the cook panel and the customer's Mini App, by the rules of
/// <see cref="OrderPlacement"/>; on a closed menu only for the cook (step 7).
/// </summary>
public sealed class OrderCancellation(PreppaDbContext db, TimeProvider clock)
{
    /// <summary>
    /// Cancels until the deadline and releases every portion; cancelling a cancelled order changes nothing.
    /// With <paramref name="allowClosedMenu"/> (the cook, step 7) an order of a closed, not yet delivered menu can be
    /// cancelled too, for seven days: its ledger charge is reversed with an <c>adjustment</c> (+total).
    /// <paramref name="beforeCommit"/> runs in the transaction once the order is cancelled (never for a
    /// repeat or a refusal).
    /// </summary>
    /// <param name="auditActor">
    /// Who the <c>courier_payment_dropped</c> audit row names (step 14: an owner acting as the cook, with the session's
    /// reason); by default the cook <paramref name="actorUserId"/>, or the system without one.
    /// </param>
    public async Task<OrderResult> CancelAsync(
        long orderId,
        CancellationToken cancellationToken,
        bool allowClosedMenu = false,
        long? actorUserId = null,
        Func<Order, OrderResult, CancellationToken, Task>? beforeCommit = null,
        AuditActor? auditActor = null,
        bool byCustomer = false)
    {
        auditActor ??= actorUserId is long cookUserId ? AuditActor.Cook(cookUserId) : null;
        var cookId = OrderLocks.CookId(db);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await OrderLocks.LockCustomerOfAsync(db, orderId, cancellationToken);
        var (order, menu, error) = await OrderLocks.LockOrderAsync(db, clock, orderId, cookId, cancellationToken, allowCancelled: true, allowClosedMenu);
        if (error is not null)
        {
            return OrderResult.Fail(error.Value);
        }

        if (order!.Status == OrderStatus.Cancelled)
        {
            return new OrderResult { Order = order };
        }

        var receipt = await PaymentReceipts.LockLiveAsync(db, cookId, orderId, cancellationToken);
        if (byCustomer && receipt?.Status == ReceiptStatus.Confirmed)
        {
            return OrderResult.Fail(OrderError.ReceiptConfirmed);
        }

        if (receipt?.Status == ReceiptStatus.Pending)
        {
            PaymentReceipts.RejectBySystem(receipt, clock.GetUtcNow()); // nothing to pay any more: no reason, no message
        }

        var items = await db.OrderItems.AsNoTracking().Where(item => item.OrderId == order.Id).ToListAsync(cancellationToken);
        await OrderLines.TakePortionsAsync(db, menu!.Id, items.Select(item => (item.MenuItemId, -item.Qty)), cookId, cancellationToken);
        order.Status = OrderStatus.Cancelled;

        var afterClose = menu.Status == MenuStatus.Closed;
        var refunded = 0L;
        if (afterClose)
        {
            // Step 13: cash a courier entered for this order is moot now (never in the ledger); the audit keeps it.
            var pending = await db.Payments
                .Where(payment => payment.OrderId == order.Id && payment.Status == PaymentStatus.Pending)
                .ToListAsync(cancellationToken);
            foreach (var payment in pending)
            {
                db.Payments.Remove(payment);
                db.AuditLog.Add(Infrastructure.Courier.CourierPaymentConfirmations.Dropped(
                    payment, auditActor, "courier_payment_dropped", clock.GetUtcNow()));
            }

            // The charge and any post-close edits are reversed (step 10); what was paid goes back to the customer as a
            // refund: there is no customer credit (owner, 2026-12-05). A second cancel finds nothing left to refund.
            var charged = await OrderLedger.ChargedAsync(db, order.Id, cancellationToken);
            if (charged != 0)
            {
                db.LedgerEntries.Add(new LedgerEntry
                {
                    CookId = cookId,
                    CookCustomerId = order.CookCustomerId,
                    Type = LedgerEntryType.Adjustment,
                    Amount = -charged,
                    OrderId = order.Id,
                    CreatedBy = actorUserId,
                });
            }

            refunded = await OrderLedger.PaidAsync(db, order.Id, cancellationToken);
            if (refunded > 0)
            {
                db.LedgerEntries.Add(new LedgerEntry
                {
                    CookId = cookId,
                    CookCustomerId = order.CookCustomerId,
                    Type = LedgerEntryType.Refund,
                    Amount = -refunded,
                    OrderId = order.Id,
                    CreatedBy = actorUserId,
                });
                order.PaidStatus = PaidStatus.Unpaid;
            }
        }
        else if (receipt is { Status: ReceiptStatus.Confirmed, PaymentId: null, ConfirmedAmount: > 0 })
        {
            // Step 16: the cook cancels an order whose receipt was confirmed before the close: the transfer was never
            // written to the ledger (nothing to reverse), but the money goes back to the customer, which the cook is
            // shown and the customer told. The audit keeps the amount.
            refunded = receipt.ConfirmedAmount.Value;
            order.PaidStatus = PaidStatus.Unpaid;
            db.AuditLog.Add(new AuditLogEntry
            {
                ActorType = auditActor?.Type ?? AuditActorType.System,
                ActorUserId = auditActor?.UserId,
                ImpersonatingCookId = auditActor?.ImpersonatingCookId,
                Reason = auditActor?.Reason,
                CookId = cookId,
                Action = "receipt.refund_on_cancel",
                Entity = "payment_receipt",
                EntityId = receipt.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                After = new System.Text.Json.Nodes.JsonObject { ["order_id"] = order.Id, ["refunded"] = refunded }.ToJsonString(),
                CreatedAt = clock.GetUtcNow(),
            });
        }

        await db.SaveChangesAsync(cancellationToken);
        var result = new OrderResult { Order = order, AfterClose = afterClose, Refunded = Math.Max(0, refunded) };
        if (beforeCommit is not null)
        {
            await beforeCommit(order, result, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return result;
    }
}
