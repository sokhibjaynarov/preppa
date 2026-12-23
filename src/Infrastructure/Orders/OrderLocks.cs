using Microsoft.EntityFrameworkCore;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Users;

namespace Preppa.Infrastructure.Orders;

/// <summary>
/// The locks of everything that writes an order (<see cref="OrderPlacement"/>, <see cref="OrderChanges"/>,
/// <see cref="OrderCancellation"/>, <see cref="OrderHandOver"/>), with the checks made under them.
/// Locks are always taken customer first (<see cref="CustomerLock"/>), then menu (FOR SHARE), then order (FOR UPDATE), then
/// menu items in id order, so closing a menu (FOR UPDATE on the menu) and erasing a customer wait for in-flight orders and
/// nothing deadlocks.
/// </summary>
internal static class OrderLocks
{
    /// <summary>The tenant whose order is written: raw SQL bypasses the tenant filter, so every lock names it.</summary>
    public static long CookId(PreppaDbContext db) => db.CurrentCookId
        ?? throw new InvalidOperationException("Orders need a tenant scope (cook or customer session).");

    /// <summary>Takes <see cref="CustomerLock"/> for the order's customer (cook_customer_id never changes), before any row lock.</summary>
    public static async Task LockCustomerOfAsync(PreppaDbContext db, long orderId, CancellationToken cancellationToken)
    {
        var customerId = await db.Orders.Where(order => order.Id == orderId)
            .Select(order => (long?)order.CookCustomerId)
            .FirstOrDefaultAsync(cancellationToken);
        if (customerId is long id)
        {
            await CustomerLock.TakeAsync(db, id, cancellationToken);
        }
    }

    public static OrderError? CheckMenu(DailyMenu? menu, TimeProvider clock)
    {
        if (menu is null)
        {
            return OrderError.MenuNotFound;
        }

        if (menu.Status != MenuStatus.Open)
        {
            return OrderError.MenuNotOpen;
        }

        return clock.GetUtcNow() >= menu.DeadlineAt ? OrderError.DeadlinePassed : null;
    }

    /// <summary>FOR SHARE: closing or editing the menu waits until this transaction ends. Raw SQL adds cook_id itself.</summary>
    public static async Task<DailyMenu?> LockMenuAsync(PreppaDbContext db, long menuId, long cookId, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM daily_menus WHERE id = {menuId} AND cook_id = {cookId} FOR SHARE", cancellationToken);
        return await db.DailyMenus.AsNoTracking().FirstOrDefaultAsync(menu => menu.Id == menuId, cancellationToken);
    }

    /// <summary>Locks the menu (FOR SHARE), then the order (FOR UPDATE), and checks both are still editable.</summary>
    public static async Task<(Order? Order, DailyMenu? Menu, OrderError? Error)> LockOrderAsync(
        PreppaDbContext db, TimeProvider clock, long orderId, long cookId, CancellationToken cancellationToken, bool allowCancelled = false, bool allowClosedMenu = false)
    {
        var menuId = await db.Orders.Where(order => order.Id == orderId)
            .Select(order => (long?)order.MenuId)
            .FirstOrDefaultAsync(cancellationToken);
        if (menuId is null)
        {
            return (null, null, OrderError.OrderNotFound);
        }

        var menu = await LockMenuAsync(db, menuId.Value, cookId, cancellationToken);
        await db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM orders WHERE id = {orderId} AND cook_id = {cookId} FOR UPDATE", cancellationToken);
        var order = await db.Orders.FirstAsync(row => row.Id == orderId, cancellationToken);
        if (await ForgottenCustomers.IsForgottenAsync(db, order.CookCustomerId, cancellationToken))
        {
            return (null, null, OrderError.CustomerForgotten);
        }

        if (order.Status == OrderStatus.Cancelled && allowCancelled)
        {
            return (order, menu, null);
        }

        var afterClose = allowClosedMenu && menu?.Status == MenuStatus.Closed;
        if (afterClose && !OrderChangeRules.MayStillChange(menu!.Date, clock.GetUtcNow()))
        {
            return (null, null, OrderError.MenuFinished);
        }

        if (!OrderChangeRules.Editable(order.Status, afterClose))
        {
            return (null, null, OrderError.OrderNotEditable);
        }

        return !afterClose && CheckMenu(menu, clock) is { } menuError ? (null, null, menuError) : (order, menu, null);
    }
}
