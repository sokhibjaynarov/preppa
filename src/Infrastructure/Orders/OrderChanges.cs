using Microsoft.EntityFrameworkCore;
using Preppa.Domain.Cooks;
using Preppa.Domain.Delivery;
using Preppa.Domain.Finance;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Infrastructure.Orders;

/// <summary>
/// The one place orders are changed, for the cook panel and the customer's Mini App, by the rules of
/// <see cref="OrderPlacement"/>; on a closed menu only for the cook (step 10).
/// </summary>
public sealed class OrderChanges(PreppaDbContext db, TimeProvider clock)
{
    /// <summary>
    /// Replaces the order's lines, address, payment method and comment until the deadline. Portions move by the
    /// difference: decreases are released, increases are taken with the limit check; if any increase does not fit,
    /// the whole change is rejected and nothing changes.
    /// </summary>
    /// <param name="beforeCommit">
    /// Runs inside the transaction once the change is saved (never for a refusal), with the order still locked; what
    /// it changes or adds to the context commits with the change or not at all.
    /// </param>
    /// <param name="allowClosedMenu">
    /// The cook (step 10): an order of a closed, not yet delivered menu may change too, for seven days
    /// (<see cref="OrderChangeRules.MayStillChange"/>). The address stays; the delivery fee and discount stay (the fee is
    /// not recomputed after the close; the discount never exceeds the new amount); the ledger gets an <c>adjustment</c> of
    /// old − new; a paid order that grows is unpaid again.
    /// </param>
    public async Task<OrderResult> ChangeAsync(
        long orderId,
        ChangeOrderRequest request,
        CancellationToken cancellationToken,
        Func<Order, OrderResult, CancellationToken, Task>? beforeCommit = null,
        bool allowClosedMenu = false,
        long? actorUserId = null,
        bool byCustomer = false)
    {
        if (!OrderInput.IsValid(request.Lines, request.Comment) || !OrderInput.ValidManualFee(request.ManualDeliveryFee))
        {
            return OrderResult.Fail(OrderError.InvalidRequest);
        }

        var cookId = OrderLocks.CookId(db);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await OrderLocks.LockCustomerOfAsync(db, orderId, cancellationToken);
        var (order, menu, error) = await OrderLocks.LockOrderAsync(db, clock, orderId, cookId, cancellationToken, allowClosedMenu: allowClosedMenu);
        if (error is not null)
        {
            return OrderResult.Fail(error.Value);
        }

        // Step 16: a confirmed receipt locks the order for the customer; the cook still changes it (the close settles it).
        var receipt = await PaymentReceipts.LockLiveAsync(db, cookId, orderId, cancellationToken);
        if (byCustomer && receipt?.Status == ReceiptStatus.Confirmed)
        {
            return OrderResult.Fail(OrderError.ReceiptConfirmed);
        }

        var oldItems = await db.OrderItems.Where(item => item.OrderId == orderId).ToListAsync(cancellationToken);
        if (request.ExpectedVersion is { } expected
            && expected != OrderVersion.Of(order!, oldItems.Select(item => (item.MenuItemId, item.Qty))))
        {
            return OrderResult.Fail(OrderError.OrderChanged);
        }

        if (menu!.Status == MenuStatus.Closed)
        {
            return await ChangeAfterCloseAsync(order!, menu, oldItems, request, actorUserId, receipt, transaction, beforeCommit, cancellationToken);
        }

        var customerId = order!.CookCustomerId;
        var customer = await db.CookCustomers.AsNoTracking().SingleAsync(row => row.Id == customerId, cancellationToken);
        var change = ChangeOf(request, oldItems);
        var moves = OrderChangeRules.Moves(order, change);

        // The same address keeps the order's copy (even if the address was edited or archived since); another one is
        // checked like a new order's and replaces it.
        Address? address = null;
        if (!request.Pickup)
        {
            if (request.AddressId is not long addressId)
            {
                return OrderResult.Fail(OrderError.AddressRequired);
            }

            if (moves)
            {
                address = await OrderDelivery.FindAllowedAddressAsync(db, addressId, customer, request.AllowedSharedAddressIds, cancellationToken);
                if (address is null)
                {
                    return OrderResult.Fail(OrderError.AddressNotFound);
                }
            }
        }

        var prices = await OrderLines.MenuPricesAsync(db, menu!.Id, request.Lines, cancellationToken);
        if (prices is null)
        {
            db.ChangeTracker.Clear();
            return OrderResult.Fail(OrderError.ItemNotOnMenu);
        }

        // The same address: its point as copied on the order.
        var point = address is null && !request.Pickup ? AddressSnapshot.Parse(order.AddressSnapshot) : null;
        var (lat, lng) = (address?.Lat ?? point?.Lat, address?.Lng ?? point?.Lng);
        var terms = await OrderDelivery.TermsAsync(db, cancellationToken);
        if (OrderChangeRules.NeedsNewFee(order, change, DeliveryRules.TakesTypedFee(terms, DeliveryRules.DistanceKm(terms, lat, lng))))
        {
            // A fee the cook typed stays unless a new one is typed or the order goes elsewhere.
            var typedFee = request.ManualDeliveryFee ?? (moves ? null : order.DeliveryFee);
            var delivery = OrderDelivery.Quote(terms, request.Pickup, lat, lng, request.Lines, prices, typedFee);
            if (OrderDelivery.Refusal(delivery.Quote) is { } refused)
            {
                db.ChangeTracker.Clear();
                return OrderResult.Fail(refused);
            }

            OrderDelivery.SetDelivery(order, delivery, address);
        }

        var previousTotal = order.Total;
        order.PaymentMethod = request.PaymentMethod;
        order.Comment = OrderInput.NormalizeComment(request.Comment);
        OrderLines.SetAmounts(order, request.Lines, prices, order.DeliveryFee);
        if (request.Expected is { } expectedCost && expectedCost != OrderCost.Of(order))
        {
            var cost = OrderCost.Of(order);
            db.ChangeTracker.Clear();
            return new OrderResult { Error = OrderError.CostChanged, Cost = cost };
        }

        // Step 16: a pending receipt stays pending (the cook sees the amount changed) unless the order is no longer paid by
        // card; a confirmed one keeps the order paid only while its new total is covered. The close writes the payment and
        // gives back what is over the total: both sides hear that now, with the change that causes it.
        var result = new OrderResult { Order = order };
        if (receipt?.Status == ReceiptStatus.Pending && order.PaymentMethod != OrderPaymentMethod.Card)
        {
            PaymentReceipts.RejectBySystem(receipt, clock.GetUtcNow());
        }
        else if (receipt is { Status: ReceiptStatus.Confirmed, ConfirmedAmount: { } covered })
        {
            order.PaidStatus = order.Total > covered ? PaidStatus.Unpaid : PaidStatus.Paid;
            if (order.Total != previousTotal)
            {
                result = result with { PreviousTotal = previousTotal, Refunded = Math.Max(0, covered - order.Total) };
            }
        }

        var deltas = oldItems.Select(item => (item.MenuItemId, Qty: -item.Qty))
            .Concat(request.Lines.Select(line => (line.MenuItemId, line.Qty)))
            .GroupBy(delta => delta.MenuItemId)
            .Select(group => (MenuItemId: group.Key, Qty: group.Sum(delta => delta.Qty)))
            .Where(delta => delta.Qty != 0);

        var soldOut = await OrderLines.TakePortionsAsync(db, menu.Id, deltas, cookId, cancellationToken);
        if (soldOut.Count > 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            db.ChangeTracker.Clear();
            return await OrderLines.SoldOutAsync(db, menu.Id, soldOut, request.Lines, cancellationToken);
        }

        var kept = await OrderLines.RemoveLinesAsync(db, oldItems, cancellationToken);
        await OrderLines.AddLinesAsync(db, order, request.Lines, prices, kept, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);

        if (beforeCommit is not null)
        {
            await beforeCommit(order, result, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    /// <summary>
    /// A change on a closed menu (step 10), inside <see cref="ChangeAsync"/>'s transaction with the customer, menu and
    /// order locked. Never touches the order's delivery fee or the earlier ledger rows.
    /// </summary>
    private async Task<OrderResult> ChangeAfterCloseAsync(
        Order order,
        DailyMenu menu,
        List<OrderItem> oldItems,
        ChangeOrderRequest request,
        long? actorUserId,
        PaymentReceipt? receipt,
        Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction,
        Func<Order, OrderResult, CancellationToken, Task>? beforeCommit,
        CancellationToken cancellationToken)
    {
        if (OrderChangeRules.LockedAfterClose(order, ChangeOf(request, oldItems)) is { } locked)
        {
            return OrderResult.Fail(locked == OrderChangeLock.Fulfillment ? OrderError.OrderFulfillmentLocked : OrderError.OrderAddressLocked);
        }

        var prices = await OrderLines.MenuPricesAsync(db, menu.Id, request.Lines, cancellationToken);
        if (prices is null)
        {
            db.ChangeTracker.Clear();
            return OrderResult.Fail(OrderError.ItemNotOnMenu);
        }

        var previous = order.Total;
        order.PaymentMethod = request.PaymentMethod;
        order.Comment = OrderInput.NormalizeComment(request.Comment);
        OrderLines.SetAmountsAfterClose(order, request.Lines, prices);
        var delta = order.Total - previous;

        var deltas = oldItems.Select(item => (item.MenuItemId, Qty: -item.Qty))
            .Concat(request.Lines.Select(line => (line.MenuItemId, line.Qty)))
            .GroupBy(change => change.MenuItemId)
            .Select(group => (MenuItemId: group.Key, Qty: group.Sum(change => change.Qty)))
            .Where(change => change.Qty != 0);
        var soldOut = await OrderLines.TakePortionsAsync(db, menu.Id, deltas, order.CookId, cancellationToken);
        if (soldOut.Count > 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            db.ChangeTracker.Clear();
            return await OrderLines.SoldOutAsync(db, menu.Id, soldOut, request.Lines, cancellationToken);
        }

        // Shrank below what was paid: the excess goes back to the customer (no customer credit, owner 2026-12-05).
        var paid = await OrderLedger.PaidAsync(db, order.Id, cancellationToken);
        var refunded = Math.Max(0, paid - order.Total);
        if (refunded > 0)
        {
            db.LedgerEntries.Add(new LedgerEntry
            {
                CookId = order.CookId,
                CookCustomerId = order.CookCustomerId,
                Type = LedgerEntryType.Refund,
                Amount = -refunded,
                OrderId = order.Id,
                CreatedBy = actorUserId,
            });
            paid = order.Total;
        }

        if (order.PaidStatus == PaidStatus.Paid && order.Total > paid)
        {
            order.PaidStatus = PaidStatus.Unpaid; // grew past what was paid: the difference is owed (decision 7)
        }
        else if (order.PaidStatus == PaidStatus.Unpaid && paid > 0 && paid >= order.Total)
        {
            order.PaidStatus = PaidStatus.Paid; // shrank to what was already paid in part
        }

        if (delta != 0)
        {
            db.LedgerEntries.Add(new LedgerEntry
            {
                CookId = order.CookId,
                CookCustomerId = order.CookCustomerId,
                Type = LedgerEntryType.Adjustment,
                Amount = -delta, // old − new: more food is more debt
                OrderId = order.Id,
                CreatedBy = actorUserId,
            });
        }

        // A waiting receipt for an order that is no longer paid by card is turned down by the system (as before the close):
        // otherwise the cook could confirm it and pay a cash order "by card".
        if (receipt?.Status == ReceiptStatus.Pending && order.PaymentMethod != OrderPaymentMethod.Card)
        {
            PaymentReceipts.RejectBySystem(receipt, clock.GetUtcNow());
        }

        var kept = await OrderLines.RemoveLinesAsync(db, oldItems, cancellationToken);
        await OrderLines.AddLinesAsync(db, order, request.Lines, prices, kept, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);

        var result = new OrderResult { Order = order, AfterClose = true, PreviousTotal = previous, Refunded = refunded };
        if (beforeCommit is not null)
        {
            await beforeCommit(order, result, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    /// <summary>The request next to the order's lines as they are: what <see cref="OrderChangeRules"/> decides on.</summary>
    internal static OrderChange ChangeOf(ChangeOrderRequest request, IReadOnlyList<OrderItem> oldItems) => new(
        request.Pickup,
        request.AddressId,
        LinesChanged: !oldItems.Select(item => (item.MenuItemId, item.Qty)).OrderBy(line => line.MenuItemId)
            .SequenceEqual(request.Lines.Select(line => (line.MenuItemId, line.Qty)).OrderBy(line => line.MenuItemId)),
        request.ManualDeliveryFee);
}
