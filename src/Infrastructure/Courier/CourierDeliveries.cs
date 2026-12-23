using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Preppa.Domain.Delivery;
using Preppa.Domain.Orders;
using Preppa.Domain.Platform;
using Preppa.Infrastructure.Orders;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Infrastructure.Courier;

/// <summary>An order a courier action moved on: who to tell.</summary>
public sealed record CourierOrderChange(long OrderId, long CookCustomerId, long AddressId);

public enum CourierDeliveryError
{
    /// <summary>An order or address outside the link (or none at all): nothing says whether it exists.</summary>
    NotFound,
}

public sealed record CourierDeliveryResult(IReadOnlyList<CourierOrderChange> Changed, CourierDeliveryError? Error = null);

/// <summary>
/// The courier's "Yo'lga chiqdim" and "Yetkazildi" (SPEC "Kuryer" 4–5, step 13 decision 8): orders of the link go
/// preparing → on the way → delivered (straight to delivered is fine); cancelled and delivered orders are left alone, so
/// a second tap changes nothing and tells nobody twice. The menu stays closed; the ledger is not touched (the charge was
/// written at the close). The customers, then the menu FOR SHARE, then the orders FOR UPDATE in id order (as <c>OrderLocks</c>).
/// <c>beforeCommit</c> gets the orders that changed (the customers' bot messages are queued there).
/// </summary>
public sealed class CourierDeliveries(PreppaDbContext db, TimeProvider clock)
{
    public Task<CourierDeliveryResult> DepartAsync(
        CourierScope scope, Func<IReadOnlyList<CourierOrderChange>, CancellationToken, Task>? beforeCommit, CancellationToken cancellationToken) =>
        MoveAsync(scope, ScopeOrders(scope), depart: true, beforeCommit, cancellationToken);

    /// <summary>One or more orders (<paramref name="orderIds"/>), or every order at one address of the link.</summary>
    public async Task<CourierDeliveryResult> DeliverAsync(
        CourierScope scope,
        IReadOnlyCollection<long>? orderIds,
        long? addressId,
        Func<IReadOnlyList<CourierOrderChange>, CancellationToken, Task>? beforeCommit,
        CancellationToken cancellationToken)
    {
        if (addressId is long address)
        {
            if (!scope.Covers(address) || !await ScopeOrders(scope).AnyAsync(order => order.AddressId == address, cancellationToken))
            {
                return new CourierDeliveryResult([], CourierDeliveryError.NotFound);
            }

            return await MoveAsync(scope, ScopeOrders(scope).Where(order => order.AddressId == address), depart: false, beforeCommit, cancellationToken);
        }

        var ids = (orderIds ?? []).Distinct().ToArray();
        if (ids.Length == 0 || await ScopeOrders(scope).CountAsync(order => ids.Contains(order.Id), cancellationToken) != ids.Length)
        {
            return new CourierDeliveryResult([], CourierDeliveryError.NotFound);
        }

        return await MoveAsync(scope, ScopeOrders(scope).Where(order => ids.Contains(order.Id)), depart: false, beforeCommit, cancellationToken);
    }

    /// <summary>
    /// The link's orders: its menu, its addresses (the tenant filter already limits them to its cook). Only deliveries:
    /// pickup and taxi orders never ride with a courier (19-qadam).
    /// </summary>
    internal IQueryable<Order> ScopeOrders(CourierScope scope)
    {
        var orders = db.Orders.Where(order => order.MenuId == scope.MenuId && order.Fulfillment == OrderFulfillment.Delivery && order.AddressId != null);
        if (scope.AddressIds is { } addressIds)
        {
            orders = orders.Where(order => addressIds.Contains(order.AddressId!.Value));
        }

        return orders;
    }

    private async Task<CourierDeliveryResult> MoveAsync(
        CourierScope scope,
        IQueryable<Order> candidates,
        bool depart,
        Func<IReadOnlyList<CourierOrderChange>, CancellationToken, Task>? beforeCommit,
        CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Their customers hear about it: one whose data is being erased is waited for, and is nobody to write to by then.
        // An order added after this line waits for the next tap.
        var customerIds = await candidates.Select(order => order.CookCustomerId).Distinct().ToArrayAsync(cancellationToken);
        await CustomerLock.TakeAsync(db, customerIds, cancellationToken);
        await db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM daily_menus WHERE id = {scope.MenuId} AND cook_id = {scope.CookId} FOR SHARE", cancellationToken);
        var ids = await candidates.Where(order => customerIds.Contains(order.CookCustomerId))
            .OrderBy(order => order.Id).Select(order => order.Id).ToArrayAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM orders WHERE id = ANY({ids}) AND cook_id = {scope.CookId} ORDER BY id FOR UPDATE", cancellationToken);
        var orders = await db.Orders.Where(order => ids.Contains(order.Id)).OrderBy(order => order.Id).ToListAsync(cancellationToken);

        var changed = new List<CourierOrderChange>();
        foreach (var order in orders)
        {
            if (depart ? CourierLinkRules.CanDepart(order.Status) : CourierLinkRules.CanDeliver(order.Status))
            {
                order.Status = depart ? OrderStatus.OnTheWay : OrderStatus.Delivered;
                if (!depart)
                {
                    order.DeliveredAt = now;
                }

                changed.Add(new CourierOrderChange(order.Id, order.CookCustomerId, order.AddressId!.Value));
            }
        }

        var started = false;
        if (depart)
        {
            var link = await db.CourierLinks.FirstAsync(row => row.Id == scope.LinkId, cancellationToken);
            if (link.StartedAt is null)
            {
                link.StartedAt = now;
                started = true;
            }
        }

        if (changed.Count == 0 && !started)
        {
            return new CourierDeliveryResult([]);
        }

        db.AuditLog.Add(new AuditLogEntry
        {
            ActorType = AuditActorType.Courier,
            CourierLinkId = scope.LinkId,
            CookId = scope.CookId,
            Action = depart ? "courier_departed" : "courier_delivered",
            Entity = "courier_link",
            EntityId = scope.LinkId.ToString(CultureInfo.InvariantCulture),
            After = new JsonObject
            {
                ["status"] = depart ? "on_the_way" : "delivered",
                ["order_ids"] = new JsonArray(changed.Select(row => (JsonNode)row.OrderId).ToArray()),
            }.ToJsonString(),
            CreatedAt = now,
        });
        await db.SaveChangesAsync(cancellationToken);
        if (beforeCommit is not null && changed.Count > 0)
        {
            await beforeCommit(changed, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return new CourierDeliveryResult(changed);
    }
}
