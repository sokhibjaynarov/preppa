using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Analytics;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Orders;
using Oshpazim.Domain.Platform;
using Oshpazim.Infrastructure.Audit;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Infrastructure.Orders;

public enum PaymentError
{
    NotFound,

    /// <summary>The menu has not closed yet: the order has no ledger charge to pay.</summary>
    MenuNotClosed,
    OrderCancelled,

    /// <summary>Only cash and card transfers are marked by hand.</summary>
    InvalidMethod,

    /// <summary>
    /// Step 13 decision 12: a courier entered cash for one of the orders; the cook confirms or rejects that first, so the
    /// same cash is never counted twice.
    /// </summary>
    PendingCourierPayments,
}

/// <param name="PaidOrderIds">Orders this call marked paid (none for a repeat).</param>
public sealed record PaymentResult(IReadOnlyList<long> PaidOrderIds, PaymentError? Error = null);

/// <summary>
/// The cook's "To'landi" mark (SPEC stage 1 "to'ladi belgisi", step 7 minimal form): for one order, or every unpaid
/// cash order of an address ("Hammasi to'landi" after the courier collected the cash). Per order, in one transaction:
/// a confirmed <c>payments</c> row, a <c>payment</c> ledger entry (+total, so the closing charge is balanced), the order
/// paid, an <c>audit_log</c> row (the <see cref="AuditActor"/>: the cook, or an owner acting as the cook) and a
/// <c>payment_marked</c> event. Only orders of a closed or delivered menu: before the close there is no charge yet. A
/// paid order is skipped, so pressing twice creates no second payment (the order row is locked FOR UPDATE). Step 10: a
/// partly paid order is paid only what is left (from the ledger). Lock order as in <see cref="OrderService"/>: the customers (<see cref="CustomerLock"/>), menu FOR SHARE,
/// then orders FOR UPDATE in id order.
/// </summary>
public sealed class OrderPayments(OshpazimDbContext db, TimeProvider clock)
{
    private long CookId => db.CurrentCookId ?? throw new InvalidOperationException("Payments need the cook's tenant.");

    public async Task<PaymentResult> MarkOrderPaidAsync(
        long orderId, PaymentMethod method, AuditActor actor, CancellationToken cancellationToken)
    {
        if (method is not (PaymentMethod.Cash or PaymentMethod.Card))
        {
            return new PaymentResult([], PaymentError.InvalidMethod);
        }

        var menuId = await db.Orders.Where(order => order.Id == orderId).Select(order => (long?)order.MenuId)
            .FirstOrDefaultAsync(cancellationToken);
        if (menuId is null)
        {
            return new PaymentResult([], PaymentError.NotFound);
        }

        return await MarkAsync(menuId.Value, [orderId], _ => method, actor, cancellationToken);
    }

    /// <summary>Every unpaid cash order of the address on this menu (credit and card orders are left alone).</summary>
    public async Task<PaymentResult> MarkAddressCashPaidAsync(
        long menuId, long addressId, AuditActor actor, CancellationToken cancellationToken)
    {
        var ids = await db.Orders
            .Where(order => order.MenuId == menuId && order.AddressId == addressId && order.Status != OrderStatus.Cancelled
                && order.PaymentMethod == OrderPaymentMethod.Cash && order.PaidStatus == PaidStatus.Unpaid)
            .OrderBy(order => order.Id)
            .Select(order => order.Id)
            .ToListAsync(cancellationToken);
        if (!await db.DailyMenus.AnyAsync(menu => menu.Id == menuId, cancellationToken))
        {
            return new PaymentResult([], PaymentError.NotFound);
        }

        return await MarkAsync(menuId, ids, _ => PaymentMethod.Cash, actor, cancellationToken, skipCancelled: true);
    }

    private async Task<PaymentResult> MarkAsync(
        long menuId,
        IReadOnlyList<long> orderIds,
        Func<Order, PaymentMethod> methodOf,
        AuditActor actor,
        CancellationToken cancellationToken,
        bool skipCancelled = false)
    {
        var cookId = CookId;
        var now = clock.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var customerIds = await db.Orders.Where(order => orderIds.Contains(order.Id)).Select(order => order.CookCustomerId)
            .ToListAsync(cancellationToken);
        await CustomerLock.TakeAsync(db, customerIds, cancellationToken);
        await db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM daily_menus WHERE id = {menuId} AND cook_id = {cookId} FOR SHARE", cancellationToken);
        var status = await db.DailyMenus.Where(menu => menu.Id == menuId).Select(menu => (MenuStatus?)menu.Status)
            .FirstOrDefaultAsync(cancellationToken);
        if (status is null)
        {
            return new PaymentResult([], PaymentError.NotFound);
        }

        if (status is not (MenuStatus.Closed or MenuStatus.Delivered))
        {
            return new PaymentResult([], PaymentError.MenuNotClosed);
        }

        var ids = orderIds.Order().ToArray();
        await db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM orders WHERE id = ANY({ids}) AND cook_id = {cookId} AND menu_id = {menuId} ORDER BY id FOR UPDATE",
            cancellationToken);
        var orders = await db.Orders.Where(order => ids.Contains(order.Id) && order.MenuId == menuId)
            .OrderBy(order => order.Id).ToListAsync(cancellationToken);
        if (await db.Payments.AnyAsync(
                payment => payment.OrderId != null && ids.Contains(payment.OrderId.Value) && payment.Status == PaymentStatus.Pending,
                cancellationToken))
        {
            return new PaymentResult([], PaymentError.PendingCourierPayments);
        }

        // Step 10: an order may already be paid in part (a payment by total amount); "To'landi" pays what is left.
        var paidSoFar = await db.LedgerEntries
            .Where(entry => entry.OrderId != null && ids.Contains(entry.OrderId.Value)
                && (entry.Type == LedgerEntryType.Payment || entry.Type == LedgerEntryType.Refund))
            .GroupBy(entry => entry.OrderId!.Value)
            .Select(group => new { OrderId = group.Key, Sum = group.Sum(entry => entry.Amount) })
            .ToDictionaryAsync(row => row.OrderId, row => row.Sum, cancellationToken);

        var paid = new List<long>();
        foreach (var order in orders)
        {
            if (order.Status == OrderStatus.Cancelled)
            {
                if (skipCancelled)
                {
                    continue;
                }

                return new PaymentResult([], PaymentError.OrderCancelled);
            }

            if (order.PaidStatus == PaidStatus.Paid)
            {
                continue;
            }

            await PayLockedAsync(db, order, methodOf(order), actor, paidSoFar.GetValueOrDefault(order.Id), now, cancellationToken);
            paid.Add(order.Id);
        }

        if (paid.Count == 0)
        {
            return new PaymentResult([]);
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new PaymentResult(paid);
    }

    /// <summary>
    /// Pays an unpaid, live order whose customer, menu and row are locked in the caller's transaction: the order paid, and
    /// for what is left (<paramref name="paidSoFar"/>: payments less refunds on it) a confirmed <c>payments</c> row and a
    /// <c>payment</c> ledger entry, an <c>audit_log</c> row and a <c>payment_marked</c> event. A 0 so'm remainder writes
    /// no payment. Shared by "To'landi" and step 16's receipt confirmed after the close. Saves the payment (for its id);
    /// the rest is saved by the caller.
    /// </summary>
    internal static async Task<Payment?> PayLockedAsync(
        OshpazimDbContext db, Order order, PaymentMethod method, AuditActor actor, long paidSoFar, DateTimeOffset now, CancellationToken cancellationToken)
    {
        order.PaidStatus = PaidStatus.Paid;
        Payment? payment = null;
        var remaining = order.Total - paidSoFar;
        if (remaining > 0)
        {
            payment = new Payment
            {
                CookId = order.CookId,
                CookCustomerId = order.CookCustomerId,
                Amount = remaining,
                Method = method,
                Status = PaymentStatus.Confirmed,
                CreatedBy = actor.UserId,
            };
            db.Payments.Add(payment);
            await db.SaveChangesAsync(cancellationToken);
            db.LedgerEntries.Add(new LedgerEntry
            {
                CookId = order.CookId,
                CookCustomerId = order.CookCustomerId,
                Type = LedgerEntryType.Payment,
                Amount = payment.Amount,
                OrderId = order.Id,
                PaymentId = payment.Id,
                CreatedBy = actor.UserId,
            });
        }

        db.AuditLog.Add(new AuditLogEntry
        {
            ActorType = actor.Type,
            ActorUserId = actor.UserId,
            ImpersonatingCookId = actor.ImpersonatingCookId,
            Reason = actor.Reason,
            CookId = order.CookId,
            Action = "payment_marked",
            Entity = "order",
            EntityId = order.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Before = new JsonObject { ["paid_status"] = "unpaid" }.ToJsonString(),
            After = new JsonObject
            {
                ["paid_status"] = "paid",
                ["payment_id"] = payment?.Id,
                ["amount"] = payment?.Amount ?? 0,
                ["method"] = payment is null ? null : payment.Method.ToString().ToLowerInvariant(),
            }.ToJsonString(),
            CreatedAt = now,
        });
        db.Events.Add(new AnalyticsEvent
        {
            CookId = order.CookId,
            UserId = actor.UserId,
            Type = EventType.PaymentMarked,
            Payload = new JsonObject { ["order_id"] = order.Id, ["amount"] = payment?.Amount ?? 0 }.ToJsonString(),
        });
        return payment;
    }
}
