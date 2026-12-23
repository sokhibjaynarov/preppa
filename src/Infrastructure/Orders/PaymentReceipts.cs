using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Npgsql;
using Preppa.Domain.Analytics;
using Preppa.Domain.Cooks;
using Preppa.Domain.Finance;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;
using Preppa.Domain.Platform;
using Preppa.Infrastructure.Audit;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Receipts;

namespace Preppa.Infrastructure.Orders;

public enum ReceiptError
{
    /// <summary>No such order of this customer (or cook), or no such receipt on it: 404, existence not revealed.</summary>
    NotFound,

    /// <summary>The order is not paid by card transfer.</summary>
    NotCard,

    /// <summary>The order (or its menu) is cancelled.</summary>
    OrderCancelled,

    /// <summary>The order already has a pending or confirmed receipt.</summary>
    ReceiptExists,

    /// <summary>Five receipts were already uploaded for the order.</summary>
    AttemptsExceeded,

    /// <summary>The receipt (or the order's live receipt) is confirmed: it cannot be rejected, nor the order changed by the customer.</summary>
    ReceiptConfirmed,

    /// <summary>The receipt was rejected: it cannot be confirmed (the customer uploads a new one).</summary>
    ReceiptRejected,

    /// <summary>A courier entered cash for the order: the cook settles that first (as for "To'landi").</summary>
    PendingCourierPayments,

    /// <summary>The reject reason is longer than <see cref="PaymentReceipt.MaxRejectReason"/>.</summary>
    ReasonTooLong,

    /// <summary>The client_request_id belongs to another order's receipt.</summary>
    RequestIdInUse,

    /// <summary>The amount the cook saw is no longer the one a confirm writes (<see cref="ReceiptResult.Amount"/>).</summary>
    AmountChanged,
}

/// <param name="Changed">False for a repeat (the same request id, a second confirm or reject): no message is sent again.</param>
/// <param name="Amount">With <see cref="ReceiptError.AmountChanged"/>: what a confirm would write now.</param>
public sealed record ReceiptResult(PaymentReceipt? Receipt, ReceiptError? Error = null, bool Changed = false, long? Amount = null)
{
    internal static ReceiptResult Fail(ReceiptError error) => new(null, error);
}

/// <summary>
/// Card payment receipts (SPEC "Karta cheki", step 16). Upload: <see cref="CheckUploadAsync"/> (cheap refusals, the
/// repeat), then the image goes to the private bucket (<see cref="ReceiptFiles"/>, outside any transaction), then
/// <see cref="AddAsync"/> inserts the row under the locks; an object whose row never commits is queued for deletion. The
/// cook's confirm and reject lock as everything else that pays an order: <see cref="CustomerLock"/>, menu FOR SHARE,
/// order FOR UPDATE, receipt FOR UPDATE. A confirm before the close only marks the order paid (the ledger payment is
/// written by <c>MenuCloser</c>); after it, it pays what is left like "To'landi" (<see cref="OrderPayments.PayLockedAsync"/>).
/// </summary>
public sealed class PaymentReceipts(PreppaDbContext db, TimeProvider clock)
{
    private const string UniqueViolation = "23505";

    private long CookId => db.CurrentCookId ?? throw new InvalidOperationException("Receipts need a tenant scope.");

    /// <summary>
    /// The refusals that need no image: the same <paramref name="clientRequestId"/> returns its receipt (<c>Receipt</c>
    /// set, no error); a refusal returns its error; null receipt and no error: go on and store the image.
    /// </summary>
    public async Task<ReceiptResult> CheckUploadAsync(long orderId, long cookCustomerId, Guid clientRequestId, CancellationToken cancellationToken)
    {
        var repeat = await RepeatAsync(orderId, cookCustomerId, clientRequestId, cancellationToken);
        if (repeat is not null)
        {
            return repeat;
        }

        var order = await db.Orders.AsNoTracking().FirstOrDefaultAsync(row => row.Id == orderId && row.CookCustomerId == cookCustomerId, cancellationToken);
        if (order is null)
        {
            return ReceiptResult.Fail(ReceiptError.NotFound);
        }

        return await CanUploadAsync(order, cancellationToken) is { } error ? ReceiptResult.Fail(error) : new ReceiptResult(null);
    }

    /// <summary>
    /// Inserts the receipt for an image already stored as <paramref name="stored"/>. On a refusal or a lost race the object is
    /// queued for deletion (<see cref="ReceiptRetention.EnqueueAsync"/>), so nothing is left in the bucket without a row.
    /// <paramref name="beforeCommit"/> queues the cook's message in the same transaction. The object is already in the
    /// bucket, so the request's cancellation (a phone that dropped the connection) no longer applies: the row or the
    /// deletion is written whatever the client does.
    /// </summary>
    public async Task<ReceiptResult> AddAsync(
        long orderId,
        long cookCustomerId,
        long uploadedBy,
        Guid clientRequestId,
        StoredReceipt stored,
        Func<PaymentReceipt, Order, CancellationToken, Task>? beforeCommit)
    {
        var cookId = CookId;
        var none = CancellationToken.None;
        ReceiptResult result;
        try
        {
            try
            {
                result = await InsertAsync(cookId, orderId, cookCustomerId, uploadedBy, clientRequestId, stored, beforeCommit, none);
            }
            catch (DbUpdateException error) when (error.InnerException is PostgresException { SqlState: UniqueViolation })
            {
                db.ChangeTracker.Clear();
                result = await RepeatAsync(orderId, cookCustomerId, clientRequestId, none) ?? ReceiptResult.Fail(ReceiptError.ReceiptExists);
            }
        }
        catch
        {
            await QueueOrphanAsync(stored.ObjectKey, none);
            throw;
        }

        if (result.Receipt?.ObjectKey != stored.ObjectKey)
        {
            await ReceiptRetention.EnqueueAsync(db, stored.ObjectKey, none);
        }

        return result;
    }

    /// <summary>
    /// The save failed, so its object has no row and must go, unless the row is there after all: the server can finish a
    /// commit whose answer never comes (a dropped connection, a timeout), and the receipt would then lose its image. Asked
    /// and queued in a context of its own, because the failed one may hold a broken connection.
    /// </summary>
    private async Task QueueOrphanAsync(string objectKey, CancellationToken cancellationToken)
    {
        var options = (DbContextOptions<PreppaDbContext>)db.GetService<IDbContextOptions>();
        await using var fresh = new PreppaDbContext(options, new CookTenant());
        if (!await ReceiptRetention.IsHeldAsync(fresh, objectKey, cancellationToken))
        {
            await ReceiptRetention.EnqueueAsync(fresh, objectKey, cancellationToken);
        }
    }

    private async Task<ReceiptResult> InsertAsync(
        long cookId,
        long orderId,
        long cookCustomerId,
        long uploadedBy,
        Guid clientRequestId,
        StoredReceipt stored,
        Func<PaymentReceipt, Order, CancellationToken, Task>? beforeCommit,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await CustomerLock.TakeAsync(db, cookCustomerId, cancellationToken);
        var order = await LockOrderAsync(cookId, orderId, cancellationToken);
        if (order is null || order.CookCustomerId != cookCustomerId)
        {
            return ReceiptResult.Fail(ReceiptError.NotFound);
        }

        if (await RepeatAsync(orderId, cookCustomerId, clientRequestId, cancellationToken) is { } repeat)
        {
            return repeat;
        }

        if (await CanUploadAsync(order, cancellationToken) is { } error)
        {
            return ReceiptResult.Fail(error);
        }

        var card = PaymentCard.Parse(await db.Cooks.AsNoTracking().Select(cook => cook.PaymentDetails).SingleAsync(cancellationToken));
        var receipt = new PaymentReceipt
        {
            CookId = cookId,
            CookCustomerId = cookCustomerId,
            OrderId = orderId,
            Status = ReceiptStatus.Pending,
            AmountAtUpload = order.Total,
            CardLast4 = card?.Last4,
            CardHolder = card?.Holder,
            ObjectKey = stored.ObjectKey,
            KeyId = stored.KeyId,
            SizeBytes = stored.SizeBytes,
            ClientRequestId = clientRequestId,
            UploadedBy = uploadedBy,
            CreatedAt = clock.GetUtcNow(),
        };
        db.PaymentReceipts.Add(receipt);
        db.Events.Add(Event(cookId, uploadedBy, EventType.ReceiptUploaded, receipt.OrderId, order.Total));
        await db.SaveChangesAsync(cancellationToken);
        if (beforeCommit is not null)
        {
            await beforeCommit(receipt, order, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return new ReceiptResult(receipt, Changed: true);
    }

    /// <summary>
    /// The cook accepts the transfer. Before the close: the order is paid, <c>confirmed_amount</c> = its total now, nothing
    /// in the ledger. After it: what is left is paid now (a payment linked to the receipt), unless the order is paid already.
    /// A confirmed receipt confirms again with no change.
    /// </summary>
    /// <param name="amount">
    /// What the cook saw on the screen and checked in the bank app: what is left to pay on the order. If the order changed
    /// or was paid in part meanwhile nothing is written (<see cref="ReceiptError.AmountChanged"/>). Null: not checked (an
    /// app opened before the amount was sent).
    /// </param>
    public async Task<ReceiptResult> ConfirmAsync(
        long orderId,
        long receiptId,
        AuditActor actor,
        Func<PaymentReceipt, Order, CancellationToken, Task>? beforeCommit,
        CancellationToken cancellationToken,
        long? amount = null)
    {
        var cookId = CookId;
        var now = clock.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var locked = await LockForDecisionAsync(cookId, orderId, receiptId, cancellationToken);
        if (locked is not var (order, menu, receipt))
        {
            return ReceiptResult.Fail(ReceiptError.NotFound);
        }

        switch (receipt.Status)
        {
            case ReceiptStatus.Confirmed:
                return new ReceiptResult(receipt);
            case ReceiptStatus.Rejected:
                return ReceiptResult.Fail(ReceiptError.ReceiptRejected);
        }

        if (order.Status == OrderStatus.Cancelled || menu.Status == MenuStatus.Cancelled)
        {
            return ReceiptResult.Fail(ReceiptError.OrderCancelled);
        }

        var closed = menu.Status is MenuStatus.Closed or MenuStatus.Delivered;
        if (closed && await db.Payments.AnyAsync(payment => payment.OrderId == order.Id && payment.Status == PaymentStatus.Pending, cancellationToken))
        {
            return ReceiptResult.Fail(ReceiptError.PendingCourierPayments);
        }

        // Before the close nothing is in the ledger yet: what is left is the whole total.
        var paid = await OrderLedger.PaidAsync(db, order.Id, cancellationToken);
        var left = OrderDue.Remaining(order, paid);
        if (amount is { } seen && seen != left)
        {
            return new ReceiptResult(null, ReceiptError.AmountChanged, Amount: left);
        }

        var before = Snapshot(receipt, order);
        if (closed)
        {
            if (order.PaidStatus == PaidStatus.Unpaid)
            {
                receipt.PaymentId = (await OrderPayments.PayLockedAsync(db, order, PaymentMethod.Card, actor, paid, now, cancellationToken))?.Id;
            }
        }
        else
        {
            // Before the close the order has no charge yet: MenuCloser writes the payment with it.
            order.PaidStatus = PaidStatus.Paid;
        }

        // After the close a part may be paid already: only the rest was accepted with this receipt. Nothing left: the cook had
        // marked the order by hand, and the receipt says how.
        var accepted = closed && left > 0 ? left : order.Total;
        receipt.Status = ReceiptStatus.Confirmed;
        receipt.ConfirmedAmount = accepted;
        receipt.DecidedBy = actor.UserId;
        receipt.DecidedAt = now;
        db.AuditLog.Add(Audit(actor, cookId, "receipt.confirm", receipt, before, Snapshot(receipt, order), now));
        db.Events.Add(Event(cookId, actor.UserId, EventType.ReceiptConfirmed, order.Id, accepted));
        await db.SaveChangesAsync(cancellationToken);
        if (beforeCommit is not null)
        {
            await beforeCommit(receipt, order, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return new ReceiptResult(receipt, Changed: true);
    }

    /// <summary>The cook rejects a pending receipt (an optional plain-text reason); a rejected one rejects again with no change.</summary>
    public async Task<ReceiptResult> RejectAsync(
        long orderId,
        long receiptId,
        string? reason,
        AuditActor actor,
        Func<PaymentReceipt, Order, CancellationToken, Task>? beforeCommit,
        CancellationToken cancellationToken)
    {
        reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (reason is { Length: > PaymentReceipt.MaxRejectReason })
        {
            return ReceiptResult.Fail(ReceiptError.ReasonTooLong);
        }

        var cookId = CookId;
        var now = clock.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var locked = await LockForDecisionAsync(cookId, orderId, receiptId, cancellationToken);
        if (locked is not var (order, _, receipt))
        {
            return ReceiptResult.Fail(ReceiptError.NotFound);
        }

        switch (receipt.Status)
        {
            case ReceiptStatus.Rejected:
                return new ReceiptResult(receipt);
            case ReceiptStatus.Confirmed:
                return ReceiptResult.Fail(ReceiptError.ReceiptConfirmed);
        }

        var before = Snapshot(receipt, order);
        receipt.Status = ReceiptStatus.Rejected;
        receipt.RejectReason = reason;
        receipt.DecidedBy = actor.UserId;
        receipt.DecidedAt = now;
        db.AuditLog.Add(Audit(actor, cookId, "receipt.reject", receipt, before, Snapshot(receipt, order), now));
        db.Events.Add(Event(cookId, actor.UserId, EventType.ReceiptRejected, order.Id, order.Total));
        await db.SaveChangesAsync(cancellationToken);
        if (beforeCommit is not null)
        {
            await beforeCommit(receipt, order, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return new ReceiptResult(receipt, Changed: true);
    }

    /// <summary>
    /// The order's live (pending or confirmed) receipt, locked FOR UPDATE in the caller's transaction (after the order),
    /// or null. Used by <see cref="OrderChanges"/> and <see cref="OrderCancellation"/>.
    /// </summary>
    internal static async Task<PaymentReceipt?> LockLiveAsync(PreppaDbContext db, long cookId, long orderId, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM payment_receipts WHERE order_id = {orderId} AND cook_id = {cookId} AND status IN ('pending', 'confirmed') FOR UPDATE",
            cancellationToken);
        return await db.PaymentReceipts
            .Where(receipt => receipt.OrderId == orderId && (receipt.Status == ReceiptStatus.Pending || receipt.Status == ReceiptStatus.Confirmed))
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>A pending receipt the system rejects (the order was cancelled, or is no longer paid by card): no reason, no message.</summary>
    internal static void RejectBySystem(PaymentReceipt receipt, DateTimeOffset now)
    {
        receipt.Status = ReceiptStatus.Rejected;
        receipt.DecidedBy = null;
        receipt.DecidedAt = now;
    }

    private async Task<ReceiptResult?> RepeatAsync(long orderId, long cookCustomerId, Guid clientRequestId, CancellationToken cancellationToken)
    {
        var existing = await db.PaymentReceipts.AsNoTracking().FirstOrDefaultAsync(receipt => receipt.ClientRequestId == clientRequestId, cancellationToken);
        if (existing is null)
        {
            return null;
        }

        return existing.OrderId == orderId && existing.CookCustomerId == cookCustomerId
            ? new ReceiptResult(existing)
            : ReceiptResult.Fail(ReceiptError.RequestIdInUse);
    }

    private async Task<ReceiptError?> CanUploadAsync(Order order, CancellationToken cancellationToken)
    {
        var menuStatus = await db.DailyMenus.Where(menu => menu.Id == order.MenuId).Select(menu => menu.Status).SingleAsync(cancellationToken);
        if (order.Status == OrderStatus.Cancelled || menuStatus == MenuStatus.Cancelled)
        {
            return ReceiptError.OrderCancelled;
        }

        if (order.PaymentMethod != OrderPaymentMethod.Card)
        {
            return ReceiptError.NotCard;
        }

        var receipts = await db.PaymentReceipts.Where(receipt => receipt.OrderId == order.Id).Select(receipt => receipt.Status).ToListAsync(cancellationToken);
        if (receipts.Any(status => status is ReceiptStatus.Pending or ReceiptStatus.Confirmed))
        {
            return ReceiptError.ReceiptExists;
        }

        return receipts.Count >= PaymentReceipt.AttemptsPerOrder ? ReceiptError.AttemptsExceeded : null;
    }

    /// <summary>Menu FOR SHARE, then the order FOR UPDATE (the caller holds the customer lock).</summary>
    private async Task<Order?> LockOrderAsync(long cookId, long orderId, CancellationToken cancellationToken)
    {
        var menuId = await db.Orders.Where(order => order.Id == orderId).Select(order => (long?)order.MenuId).FirstOrDefaultAsync(cancellationToken);
        if (menuId is null)
        {
            return null;
        }

        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM daily_menus WHERE id = {menuId} AND cook_id = {cookId} FOR SHARE", cancellationToken);
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM orders WHERE id = {orderId} AND cook_id = {cookId} FOR UPDATE", cancellationToken);
        return await db.Orders.SingleAsync(order => order.Id == orderId, cancellationToken);
    }

    private async Task<(Order Order, DailyMenu Menu, PaymentReceipt Receipt)?> LockForDecisionAsync(
        long cookId, long orderId, long receiptId, CancellationToken cancellationToken)
    {
        var customerId = await db.Orders.Where(order => order.Id == orderId).Select(order => (long?)order.CookCustomerId).FirstOrDefaultAsync(cancellationToken);
        if (customerId is not long id)
        {
            return null;
        }

        await CustomerLock.TakeAsync(db, id, cancellationToken);
        var order = await LockOrderAsync(cookId, orderId, cancellationToken);
        if (order is null)
        {
            return null;
        }

        await db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM payment_receipts WHERE id = {receiptId} AND order_id = {orderId} AND cook_id = {cookId} FOR UPDATE", cancellationToken);
        var receipt = await db.PaymentReceipts.FirstOrDefaultAsync(row => row.Id == receiptId && row.OrderId == orderId, cancellationToken);
        if (receipt is null)
        {
            return null;
        }

        var menu = await db.DailyMenus.SingleAsync(row => row.Id == order.MenuId, cancellationToken);
        return (order, menu, receipt);
    }

    private static JsonObject Snapshot(PaymentReceipt receipt, Order order) => new()
    {
        ["status"] = receipt.Status.ToString().ToLowerInvariant(),
        ["order_id"] = order.Id,
        ["order_total"] = order.Total,
        ["paid_status"] = order.PaidStatus.ToString().ToLowerInvariant(),
        ["confirmed_amount"] = receipt.ConfirmedAmount,
        ["payment_id"] = receipt.PaymentId,
    };

    private static AuditLogEntry Audit(AuditActor actor, long cookId, string action, PaymentReceipt receipt, JsonObject before, JsonObject after, DateTimeOffset now) => new()
    {
        ActorType = actor.Type,
        ActorUserId = actor.UserId,
        ImpersonatingCookId = actor.ImpersonatingCookId,
        Reason = actor.Reason,
        CookId = cookId,
        Action = action,
        Entity = "payment_receipt",
        EntityId = receipt.Id.ToString(CultureInfo.InvariantCulture),
        Before = before.ToJsonString(),
        After = after.ToJsonString(),
        CreatedAt = now,
    };

    private static AnalyticsEvent Event(long cookId, long? userId, EventType type, long orderId, long amount) => new()
    {
        CookId = cookId,
        UserId = userId,
        Type = type,
        Payload = new JsonObject { ["order_id"] = orderId, ["amount"] = amount }.ToJsonString(),
    };
}
