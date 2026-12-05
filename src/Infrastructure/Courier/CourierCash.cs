using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Delivery;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Orders;
using Oshpazim.Domain.Platform;
using Oshpazim.Infrastructure.Orders;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Infrastructure.Courier;

public enum CourierCashError
{
    /// <summary>Not an order of the link.</summary>
    NotFound,
    InvalidAmount,

    /// <summary>A card or credit order: the courier collects no cash for it.</summary>
    NotCash,

    /// <summary>Nothing is owed on the order (paid, cancelled).</summary>
    NothingOwed,

    /// <summary>More than is still owed on the order (<see cref="CourierCashResult.Remaining"/>): no customer credit.</summary>
    ExceedsRemaining,

    /// <summary>The client_request_id already belongs to another payment.</summary>
    RequestIdInUse,
}

/// <param name="Remaining">What is still owed on the order (from the ledger; pending cash does not count).</param>
public sealed record CourierCashResult(Payment? Payment, long Remaining, CourierCashError? Error = null, bool Created = false);

/// <summary>
/// The courier's "Naqd oldim" (SPEC "Kuryer" 6, step 13 decision 11): a pending cash payment for one order of the link
/// (<c>payments.order_id</c>, <c>courier_link_id</c>, no user). No ledger entry: the customer's balance changes only
/// when the cook confirms it (<see cref="CourierPaymentConfirmations"/>). An order has one pending payment; a new
/// entry corrects its amount. At most what is still owed. A repeated client_request_id returns the same payment.
/// Lock order as for every money write: the customer (<see cref="CustomerLock"/>), menu FOR SHARE, the order FOR UPDATE.
/// </summary>
public sealed class CourierCash(OshpazimDbContext db, TimeProvider clock)
{
    public async Task<CourierCashResult> EnterAsync(
        CourierScope scope, long orderId, long amount, Guid clientRequestId, CancellationToken cancellationToken)
    {
        if (amount is <= 0 or > CustomerPayments.MaxAmount || clientRequestId == Guid.Empty)
        {
            return new CourierCashResult(null, 0, CourierCashError.InvalidAmount);
        }

        var deliveries = new CourierDeliveries(db, clock);
        var target = await deliveries.ScopeOrders(scope).Where(order => order.Id == orderId)
            .Select(order => new { order.CookCustomerId, order.PaymentMethod })
            .FirstOrDefaultAsync(cancellationToken);
        if (target is null)
        {
            return new CourierCashResult(null, 0, CourierCashError.NotFound);
        }

        if (target.PaymentMethod != OrderPaymentMethod.Cash)
        {
            return new CourierCashResult(null, 0, CourierCashError.NotCash);
        }

        var now = clock.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await CustomerLock.TakeAsync(db, target.CookCustomerId, cancellationToken);
        await db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM daily_menus WHERE id = {scope.MenuId} AND cook_id = {scope.CookId} FOR SHARE", cancellationToken);
        await db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM orders WHERE id = {orderId} AND cook_id = {scope.CookId} FOR UPDATE", cancellationToken);
        var order = await db.Orders.AsNoTracking().FirstAsync(row => row.Id == orderId, cancellationToken);

        var repeat = await db.Payments.FirstOrDefaultAsync(payment => payment.ClientRequestId == clientRequestId, cancellationToken);
        var remaining = order.Total - await OrderLedger.PaidAsync(db, orderId, cancellationToken);
        if (repeat is not null)
        {
            return repeat.OrderId == orderId && repeat.CourierLinkId == scope.LinkId
                ? new CourierCashResult(repeat, remaining)
                : new CourierCashResult(null, remaining, CourierCashError.RequestIdInUse);
        }

        if (order.Status == OrderStatus.Cancelled || remaining <= 0)
        {
            return new CourierCashResult(null, Math.Max(0, remaining), CourierCashError.NothingOwed);
        }

        if (!CourierLinkRules.CashWithinRemaining(remaining, amount))
        {
            return new CourierCashResult(null, remaining, CourierCashError.ExceedsRemaining);
        }

        var payment = await db.Payments.FirstOrDefaultAsync(
            row => row.OrderId == orderId && row.Status == PaymentStatus.Pending, cancellationToken);
        long? previous = payment?.Amount;
        if (payment is null)
        {
            payment = new Payment
            {
                CookId = scope.CookId,
                CookCustomerId = order.CookCustomerId,
                Amount = amount,
                Method = PaymentMethod.Cash,
                Status = PaymentStatus.Pending,
                CourierLinkId = scope.LinkId,
                OrderId = orderId,
                ClientRequestId = clientRequestId,
            };
            db.Payments.Add(payment);
        }
        else
        {
            // A correction; through a newer link (the old one revoked) the payment moves to the courier who took it.
            payment.Amount = amount;
            payment.CourierLinkId = scope.LinkId;
            payment.ClientRequestId = clientRequestId;
        }

        await db.SaveChangesAsync(cancellationToken);
        db.AuditLog.Add(new AuditLogEntry
        {
            ActorType = AuditActorType.Courier,
            CourierLinkId = scope.LinkId,
            CookId = scope.CookId,
            Action = "courier_cash_entered",
            Entity = "payment",
            EntityId = payment.Id.ToString(CultureInfo.InvariantCulture),
            Before = previous is null ? null : new JsonObject { ["amount"] = previous }.ToJsonString(),
            After = new JsonObject { ["amount"] = amount, ["order_id"] = orderId, ["status"] = "pending" }.ToJsonString(),
            CreatedAt = now,
        });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new CourierCashResult(payment, remaining, Created: true);
    }
}
