using Microsoft.EntityFrameworkCore;
using Preppa.Domain.Orders;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Infrastructure.Orders;

/// <summary>The cook hands an order over without a courier (19-qadam): "Tayyor" and "Berildi".</summary>
public sealed class OrderHandOver(PreppaDbContext db, TimeProvider clock)
{
    /// <summary>
    /// "Tayyor" (19-qadam): a pickup order being prepared (the menu closed) is ready. Once: a repeat changes nothing and
    /// <paramref name="beforeCommit"/> (the customer's bot message) runs only the first time.
    /// </summary>
    public Task<OrderResult> MarkReadyAsync(
        long orderId, CancellationToken cancellationToken, Func<Order, OrderResult, CancellationToken, Task>? beforeCommit = null) =>
        HandOverAsync(orderId, ready: true, beforeCommit, cancellationToken);

    /// <summary>"Berildi": a pickup or taxi order is handed over (delivered). A delivery goes through the courier's list.</summary>
    public Task<OrderResult> CompleteAsync(long orderId, CancellationToken cancellationToken) =>
        HandOverAsync(orderId, ready: false, null, cancellationToken);

    private async Task<OrderResult> HandOverAsync(
        long orderId, bool ready, Func<Order, OrderResult, CancellationToken, Task>? beforeCommit, CancellationToken cancellationToken)
    {
        var cookId = OrderLocks.CookId(db);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await OrderLocks.LockCustomerOfAsync(db, orderId, cancellationToken);
        var menuId = await db.Orders.Where(order => order.Id == orderId).Select(order => (long?)order.MenuId).FirstOrDefaultAsync(cancellationToken);
        if (menuId is null)
        {
            return OrderResult.Fail(OrderError.OrderNotFound);
        }

        await OrderLocks.LockMenuAsync(db, menuId.Value, cookId, cancellationToken);
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM orders WHERE id = {orderId} AND cook_id = {cookId} FOR UPDATE", cancellationToken);
        var order = await db.Orders.FirstAsync(row => row.Id == orderId, cancellationToken);

        if (ready ? order.Fulfillment != OrderFulfillment.Pickup : order.Fulfillment == OrderFulfillment.Delivery)
        {
            return OrderResult.Fail(ready ? OrderError.OrderNotPickup : OrderError.OrderNeedsCourier);
        }

        var done = ready ? order.ReadyAt is not null && order.Status == OrderStatus.Preparing : order.Status == OrderStatus.Delivered;
        if (done)
        {
            return new OrderResult { Order = order };
        }

        if (ready ? order.Status != OrderStatus.Preparing : order.Status is not (OrderStatus.Preparing or OrderStatus.OnTheWay))
        {
            return OrderResult.Fail(OrderError.OrderNotPreparing);
        }

        var now = clock.GetUtcNow();
        if (ready)
        {
            order.ReadyAt = now;
        }
        else
        {
            order.Status = OrderStatus.Delivered;
            order.DeliveredAt = now;
        }

        await db.SaveChangesAsync(cancellationToken);
        var result = new OrderResult { Order = order, Changed = true };
        if (beforeCommit is not null)
        {
            await beforeCommit(order, result, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return result;
    }
}
