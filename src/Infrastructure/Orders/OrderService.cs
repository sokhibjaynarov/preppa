using Microsoft.EntityFrameworkCore;
using Npgsql;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Orders;
using Oshpazim.Domain.Platform;
using Oshpazim.Infrastructure.Audit;
using Oshpazim.Infrastructure.Menus;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Infrastructure.Orders;

public sealed record OrderLine(long MenuItemId, int Qty);

/// <summary>
/// An order line refused for portions (step 17). <paramref name="Reason"/>: null for a dish line; for a set line
/// <see cref="Domain.Menus.PortionPool.SetReason"/> when the set row itself ran out, else the name of the component dish
/// that ran out ("Lag'mon tugadi").
/// </summary>
public sealed record SoldOutLine(long MenuItemId, string? Reason);

public sealed record PlaceOrderRequest(
    Guid ClientRequestId,
    long MenuId,
    long CookCustomerId,
    long AddressId,
    IReadOnlyList<OrderLine> Lines,
    OrderPaymentMethod PaymentMethod,
    string? Comment,
    long CreatedBy)
{
    /// <summary>
    /// The cook's late phone order (SPEC "Qoidalar", step 7): also accepted on a closed (not yet delivered) menu. It
    /// gets no bonus (bonuses are not recomputed after the close) and its ledger charge is written at once.
    /// </summary>
    public bool AllowClosedMenu { get; init; }

    /// <inheritdoc cref="ChangeOrderRequest.AllowedSharedAddressIds"/>
    public IReadOnlySet<long>? AllowedSharedAddressIds { get; init; }
}

public sealed record ChangeOrderRequest(
    long AddressId,
    IReadOnlyList<OrderLine> Lines,
    OrderPaymentMethod PaymentMethod,
    string? Comment)
{
    /// <summary>
    /// The customer's Mini App (SPEC "Mijoz manzili qanday tanlanadi"): the shared addresses linked to the signed group
    /// ref of the request, empty without one; besides these, only the customer's own default shared address and their
    /// own active personal addresses are allowed. Null for the cook: any active shared address.
    /// </summary>
    public IReadOnlySet<long>? AllowedSharedAddressIds { get; init; }
}

public enum OrderError
{
    /// <summary>No client_request_id, no lines, a duplicate line, a quantity outside 1–99, or a comment that is too long.</summary>
    InvalidRequest,
    MenuNotFound,
    MenuNotOpen,
    DeadlinePassed,
    CustomerNotFound,
    AddressNotFound,
    ItemNotOnMenu,

    /// <summary>A line's portions ran out, or the cook marked the dish "tugadi".</summary>
    SoldOut,
    CreditNotAllowed,

    /// <summary>Over the customer's credit limit and the cook blocks such orders.</summary>
    CreditLimitExceeded,

    /// <summary>The customer already has a live order for this menu (<see cref="OrderResult.ExistingOrderId"/>).</summary>
    AlreadyOrdered,

    /// <summary>The client_request_id belongs to an order this tenant cannot see.</summary>
    RequestIdInUse,
    OrderNotFound,

    /// <summary>The order is cancelled or already past "accepted".</summary>
    OrderNotEditable,

    /// <summary>After the close the address (and so the delivery fee and bonuses) cannot change (step 10, decision 6).</summary>
    OrderAddressLocked,

    /// <summary>Step 16: the cook confirmed the order's card receipt; the customer can no longer change or cancel it.</summary>
    ReceiptConfirmed,
}

public sealed record OrderResult
{
    public Order? Order { get; init; }

    /// <summary>False when an earlier request with the same client_request_id already created the order.</summary>
    public bool Created { get; init; }

    /// <summary>Accepted although over the credit limit (the cook only warns).</summary>
    public bool CreditLimitExceeded { get; init; }

    public OrderError? Error { get; init; }

    public long? ExistingOrderId { get; init; }

    /// <summary>The order lines (menu item ids, in request order) refused for portions; a set line when any of its dishes ran out.</summary>
    public IReadOnlyList<long> SoldOutMenuItemIds { get; init; } = [];

    /// <summary><see cref="SoldOutMenuItemIds"/> with the reason of each (step 17).</summary>
    public IReadOnlyList<SoldOutLine> SoldOutLines { get; init; } = [];

    /// <summary>Placed or cancelled on a closed menu (after the deadline summary): the cook gets a separate note.</summary>
    public bool AfterClose { get; init; }

    /// <summary>With <see cref="CreditLimitExceeded"/>: the debt this order brings the customer to (<see cref="CustomerDebt"/>).</summary>
    public long? CreditDebt { get; init; }

    /// <summary>With <see cref="CreditLimitExceeded"/>: the customer's credit limit.</summary>
    public long? CreditLimit { get; init; }

    /// <summary>A change after the close (step 10): the order's total before it (the customer is told old → new).</summary>
    public long? PreviousTotal { get; init; }

    /// <summary>Given back to the customer by this cancel or edit (a <c>refund</c> ledger entry); 0 when nothing was paid over the total.</summary>
    public long Refunded { get; init; }

    internal static OrderResult Fail(OrderError error) => new() { Error = error };
}

/// <summary>
/// The one place orders are placed, changed and cancelled, for the cook panel and (step 6) the customer's Mini App.
/// Rules (SPEC "Kunlik buyurtma jarayoni", "Texnik talablar"):
/// the server checks the deadline; portions are taken with one atomic UPDATE per line; the order, its lines and
/// <c>sold_count</c> change in one transaction; a repeated <c>client_request_id</c> returns the same order;
/// a customer has at most one live order per menu.
/// Locks are always taken menu first (FOR SHARE), then order (FOR UPDATE), then menu items in id order,
/// so closing a menu (FOR UPDATE on the menu) waits for in-flight orders and nothing deadlocks.
/// </summary>
public sealed class OrderService(OshpazimDbContext db, TimeProvider clock)
{
    public const int MaxQtyPerLine = 99;

    public const int MaxLines = 30;

    public const int MaxCommentLength = 500;

    private const string UniqueViolation = "23505";
    private const string ClientRequestIdIndex = "ix_orders_client_request_id";
    private const string LiveOrderIndex = "ix_orders_menu_id_cook_customer_id";

    private long CookId => db.CurrentCookId
        ?? throw new InvalidOperationException("Orders need a tenant scope (cook or customer session).");

    /// <param name="beforeCommit">
    /// Runs inside the transaction once a new order is saved (never for a repeat or a refusal); what it adds to the
    /// context (e.g. outbox messages) commits with the order or not at all.
    /// </param>
    public async Task<OrderResult> PlaceAsync(
        PlaceOrderRequest request,
        CancellationToken cancellationToken,
        Func<Order, OrderResult, CancellationToken, Task>? beforeCommit = null)
    {
        // An empty id would match whichever order was placed without one: another customer's.
        if (request.ClientRequestId == Guid.Empty || !IsValid(request.Lines, request.Comment))
        {
            return OrderResult.Fail(OrderError.InvalidRequest);
        }

        var cookId = CookId;
        if (await FindByRequestIdAsync(request.ClientRequestId, cancellationToken) is { } repeated)
        {
            return new OrderResult { Order = repeated };
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var menu = await LockMenuAsync(request.MenuId, cookId, cancellationToken);
            var late = request.AllowClosedMenu && menu?.Status == MenuStatus.Closed;
            if (!late && CheckMenu(menu) is { } menuError)
            {
                return OrderResult.Fail(menuError);
            }

            var customer = await db.CookCustomers.AsNoTracking()
                .FirstOrDefaultAsync(row => row.Id == request.CookCustomerId, cancellationToken);
            if (customer is null)
            {
                return OrderResult.Fail(OrderError.CustomerNotFound);
            }

            var address = await FindAllowedAddressAsync(
                request.AddressId, customer, request.AllowedSharedAddressIds, cancellationToken);
            if (address is null)
            {
                return OrderResult.Fail(OrderError.AddressNotFound);
            }

            if (await LiveOrderIdAsync(menu!.Id, customer.Id, cancellationToken) is long existingId)
            {
                return await RepeatOrConflictAsync(request, existingId, cancellationToken);
            }

            var prices = await MenuPricesAsync(menu.Id, request.Lines, cancellationToken);
            if (prices is null)
            {
                return OrderResult.Fail(OrderError.ItemNotOnMenu);
            }

            var order = new Order
            {
                CookId = cookId,
                MenuId = menu.Id,
                CookCustomerId = customer.Id,
                AddressId = address.Id,
                AddressSnapshot = AddressSnapshot.From(address).ToJson(),
                PaymentMethod = request.PaymentMethod,
                Comment = NormalizeComment(request.Comment),
                CreatedBy = request.CreatedBy,
                ClientRequestId = request.ClientRequestId,
                Status = late ? OrderStatus.Preparing : OrderStatus.Accepted,
            };
            SetAmounts(order, request.Lines, prices, await DeliveryFeeAsync(address, cancellationToken));

            var credit = await CheckCreditAsync(customer.Id, customer.CreditLimit, order, exceptOrderId: null, cancellationToken);
            if (credit.Error is not null)
            {
                return credit;
            }

            var soldOut = await TakePortionsAsync(
                menu.Id, request.Lines.Select(line => (line.MenuItemId, line.Qty)), cookId, cancellationToken);
            if (soldOut.Count > 0)
            {
                await transaction.RollbackAsync(cancellationToken);
                return await SoldOutAsync(menu.Id, soldOut, request.Lines, cancellationToken);
            }

            db.Orders.Add(order);
            await db.SaveChangesAsync(cancellationToken);
            db.OrderItems.AddRange(NewItems(order, request.Lines, prices));
            if (late && order.Total > 0)
            {
                // The menu's charges were written when it closed; a late order is charged now.
                db.LedgerEntries.Add(new LedgerEntry
                {
                    CookId = cookId,
                    CookCustomerId = order.CookCustomerId,
                    Type = LedgerEntryType.OrderCharge,
                    Amount = -order.Total,
                    OrderId = order.Id,
                    CreatedBy = request.CreatedBy,
                });
            }

            await db.SaveChangesAsync(cancellationToken);

            var result = credit with { Order = order, Created = true, AfterClose = late };
            if (beforeCommit is not null)
            {
                await beforeCommit(order, result, cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            return result;
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException
        {
            SqlState: UniqueViolation,
            ConstraintName: ClientRequestIdIndex or LiveOrderIndex,
        } postgres)
        {
            // A parallel request won the race; everything this one did is rolled back.
            await transaction.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            return postgres.ConstraintName == LiveOrderIndex
                ? await RepeatOrConflictAsync(
                    request,
                    await LiveOrderIdAsync(request.MenuId, request.CookCustomerId, cancellationToken),
                    cancellationToken)
                : await FindByRequestIdAsync(request.ClientRequestId, cancellationToken) is { } winner
                    ? new OrderResult { Order = winner }
                    : OrderResult.Fail(OrderError.RequestIdInUse);
        }
    }

    /// <summary>
    /// The customer already has a live order: if a parallel request with this client_request_id created it,
    /// this is a repeat (the same order); otherwise it is a conflict naming the existing order.
    /// </summary>
    private async Task<OrderResult> RepeatOrConflictAsync(
        PlaceOrderRequest request, long? existingOrderId, CancellationToken cancellationToken)
    {
        if (await FindByRequestIdAsync(request.ClientRequestId, cancellationToken) is { } repeated)
        {
            return new OrderResult { Order = repeated };
        }

        return new OrderResult { Error = OrderError.AlreadyOrdered, ExistingOrderId = existingOrderId };
    }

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
    /// The cook (step 10): an order of a closed, not yet delivered menu may change too. The address stays; the delivery
    /// fee and discount the close gave it stay (bonuses are not recomputed; the discount never exceeds the new amount);
    /// the ledger gets an <c>adjustment</c> of old − new; a paid order that grows is unpaid again; over the credit limit
    /// only warns.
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
        if (!IsValid(request.Lines, request.Comment))
        {
            return OrderResult.Fail(OrderError.InvalidRequest);
        }

        var cookId = CookId;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockCustomerOfAsync(orderId, cancellationToken);
        var (order, menu, error) = await LockOrderAsync(orderId, cookId, cancellationToken, allowClosedMenu: allowClosedMenu);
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

        if (menu!.Status == MenuStatus.Closed)
        {
            return await ChangeAfterCloseAsync(order!, menu, request, actorUserId, receipt, transaction, beforeCommit, cancellationToken);
        }

        var customer = await db.CookCustomers.AsNoTracking()
            .SingleAsync(row => row.Id == order!.CookCustomerId, cancellationToken);

        // The same address keeps the order's copy and fee (even if the address was edited or archived since); another
        // one is checked like a new order's and replaces both.
        var deliveryFee = order!.DeliveryFee;
        if (request.AddressId != order.AddressId)
        {
            var address = await FindAllowedAddressAsync(
                request.AddressId, customer, request.AllowedSharedAddressIds, cancellationToken);
            if (address is null)
            {
                return OrderResult.Fail(OrderError.AddressNotFound);
            }

            order.AddressId = address.Id;
            order.AddressSnapshot = AddressSnapshot.From(address).ToJson();
            deliveryFee = await DeliveryFeeAsync(address, cancellationToken);
        }

        var prices = await MenuPricesAsync(menu!.Id, request.Lines, cancellationToken);
        if (prices is null)
        {
            db.ChangeTracker.Clear();
            return OrderResult.Fail(OrderError.ItemNotOnMenu);
        }

        order.PaymentMethod = request.PaymentMethod;
        order.Comment = NormalizeComment(request.Comment);
        SetAmounts(order, request.Lines, prices, deliveryFee);

        // Step 16: a pending receipt stays pending (the cook sees the amount changed) unless the order is no longer paid by
        // card; a confirmed one keeps the order paid only while its new total is covered (the close writes the payment).
        if (receipt?.Status == ReceiptStatus.Pending && order.PaymentMethod != OrderPaymentMethod.Card)
        {
            PaymentReceipts.RejectBySystem(receipt, clock.GetUtcNow());
        }
        else if (receipt?.Status == ReceiptStatus.Confirmed)
        {
            order.PaidStatus = order.Total > receipt.ConfirmedAmount ? PaidStatus.Unpaid : PaidStatus.Paid;
        }

        var credit = await CheckCreditAsync(customer.Id, customer.CreditLimit, order, exceptOrderId: order.Id, cancellationToken);
        if (credit.Error is not null)
        {
            db.ChangeTracker.Clear(); // the rejected values must not reach a later SaveChanges on this context
            return credit;
        }

        var oldItems = await db.OrderItems.Where(item => item.OrderId == order.Id).ToListAsync(cancellationToken);
        var deltas = oldItems.Select(item => (item.MenuItemId, Qty: -item.Qty))
            .Concat(request.Lines.Select(line => (line.MenuItemId, line.Qty)))
            .GroupBy(delta => delta.MenuItemId)
            .Select(group => (MenuItemId: group.Key, Qty: group.Sum(delta => delta.Qty)))
            .Where(delta => delta.Qty != 0);

        var soldOut = await TakePortionsAsync(menu.Id, deltas, cookId, cancellationToken);
        if (soldOut.Count > 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            db.ChangeTracker.Clear();
            return await SoldOutAsync(menu.Id, soldOut, request.Lines, cancellationToken);
        }

        db.OrderItems.RemoveRange(oldItems);
        db.OrderItems.AddRange(NewItems(order, request.Lines, prices));
        await db.SaveChangesAsync(cancellationToken);

        var result = credit with { Order = order };
        if (beforeCommit is not null)
        {
            await beforeCommit(order, result, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    /// <summary>
    /// Cancels until the deadline and releases every portion; cancelling a cancelled order changes nothing.
    /// With <paramref name="allowClosedMenu"/> (the cook, step 7) an order of a closed, not yet delivered menu can be
    /// cancelled too: its ledger charge is reversed with an <c>adjustment</c> (+total) and the bonuses are not
    /// recomputed. <paramref name="beforeCommit"/> runs in the transaction once the order is cancelled (never for a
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
        var cookId = CookId;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockCustomerOfAsync(orderId, cancellationToken);
        var (order, menu, error) = await LockOrderAsync(orderId, cookId, cancellationToken, allowCancelled: true, allowClosedMenu);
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
        await TakePortionsAsync(menu!.Id, items.Select(item => (item.MenuItemId, -item.Qty)), cookId, cancellationToken);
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

    /// <summary>
    /// A change on a closed menu (step 10), inside <see cref="ChangeAsync"/>'s transaction with the customer, menu and
    /// order locked. Never touches <c>bonus_applications</c>, the order's delivery fee, or the earlier ledger rows.
    /// </summary>
    private async Task<OrderResult> ChangeAfterCloseAsync(
        Order order,
        DailyMenu menu,
        ChangeOrderRequest request,
        long? actorUserId,
        PaymentReceipt? receipt,
        Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction,
        Func<Order, OrderResult, CancellationToken, Task>? beforeCommit,
        CancellationToken cancellationToken)
    {
        if (request.AddressId != order.AddressId)
        {
            return OrderResult.Fail(OrderError.OrderAddressLocked);
        }

        var prices = await MenuPricesAsync(menu.Id, request.Lines, cancellationToken);
        if (prices is null)
        {
            db.ChangeTracker.Clear();
            return OrderResult.Fail(OrderError.ItemNotOnMenu);
        }

        var customer = await db.CookCustomers.AsNoTracking().SingleAsync(row => row.Id == order.CookCustomerId, cancellationToken);
        var previous = order.Total;
        order.PaymentMethod = request.PaymentMethod;
        order.Comment = NormalizeComment(request.Comment);
        SetAmountsAfterClose(order, request.Lines, prices);
        var delta = order.Total - previous;

        var credit = await CheckCreditAfterCloseAsync(customer.Id, customer.CreditLimit, order, delta, cancellationToken);
        if (credit.Error is not null)
        {
            db.ChangeTracker.Clear();
            return credit;
        }

        var oldItems = await db.OrderItems.Where(item => item.OrderId == order.Id).ToListAsync(cancellationToken);
        var deltas = oldItems.Select(item => (item.MenuItemId, Qty: -item.Qty))
            .Concat(request.Lines.Select(line => (line.MenuItemId, line.Qty)))
            .GroupBy(change => change.MenuItemId)
            .Select(group => (MenuItemId: group.Key, Qty: group.Sum(change => change.Qty)))
            .Where(change => change.Qty != 0);
        var soldOut = await TakePortionsAsync(menu.Id, deltas, order.CookId, cancellationToken);
        if (soldOut.Count > 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            db.ChangeTracker.Clear();
            return await SoldOutAsync(menu.Id, soldOut, request.Lines, cancellationToken);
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

        db.OrderItems.RemoveRange(oldItems);
        db.OrderItems.AddRange(NewItems(order, request.Lines, prices));
        await db.SaveChangesAsync(cancellationToken);

        var result = credit with { Order = order, AfterClose = true, PreviousTotal = previous, Refunded = refunded };
        if (beforeCommit is not null)
        {
            await beforeCommit(order, result, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    /// <summary>
    /// The credit limit after the close (decision 8): the order is already in the ledger, so the debt after the edit is
    /// the ledger moved by the difference plus the open credit orders. The cook only gets a warning, never a refusal.
    /// </summary>
    private async Task<OrderResult> CheckCreditAfterCloseAsync(
        long cookCustomerId, long? creditLimit, Order order, long delta, CancellationToken cancellationToken)
    {
        if (order.PaymentMethod != OrderPaymentMethod.Credit)
        {
            return new OrderResult();
        }

        if (!await db.Cooks.AsNoTracking().Select(row => row.CreditAllowed).SingleAsync(cancellationToken))
        {
            return OrderResult.Fail(OrderError.CreditNotAllowed);
        }

        if (creditLimit is not long limit)
        {
            return new OrderResult();
        }

        var now = await CustomerDebt.ComputeAsync(db, cookCustomerId, exceptOrderId: null, cancellationToken);
        var debt = new CustomerDebt(now.LedgerBalance - delta, now.OpenCreditOrders).Total;
        return debt > limit
            ? new OrderResult { CreditLimitExceeded = true, CreditDebt = debt, CreditLimit = limit }
            : new OrderResult();
    }

    /// <summary>Takes <see cref="CustomerLock"/> for the order's customer (cook_customer_id never changes), before any row lock.</summary>
    private async Task LockCustomerOfAsync(long orderId, CancellationToken cancellationToken)
    {
        var customerId = await db.Orders.Where(order => order.Id == orderId)
            .Select(order => (long?)order.CookCustomerId)
            .FirstOrDefaultAsync(cancellationToken);
        if (customerId is long id)
        {
            await CustomerLock.TakeAsync(db, id, cancellationToken);
        }
    }

    private static bool IsValid(IReadOnlyList<OrderLine> lines, string? comment) =>
        lines.Count is > 0 and <= MaxLines
        && lines.All(line => line.Qty is > 0 and <= MaxQtyPerLine)
        && lines.Select(line => line.MenuItemId).Distinct().Count() == lines.Count
        && (comment is null || comment.Length <= MaxCommentLength);

    private static string? NormalizeComment(string? comment) =>
        string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();

    private OrderError? CheckMenu(DailyMenu? menu)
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

    private Task<Order?> FindByRequestIdAsync(Guid clientRequestId, CancellationToken cancellationToken) =>
        db.Orders.AsNoTracking().FirstOrDefaultAsync(order => order.ClientRequestId == clientRequestId, cancellationToken);

    private Task<long?> LiveOrderIdAsync(long menuId, long cookCustomerId, CancellationToken cancellationToken) =>
        db.Orders.AsNoTracking()
            .Where(order => order.MenuId == menuId && order.CookCustomerId == cookCustomerId
                && order.Status != OrderStatus.Cancelled)
            .Select(order => (long?)order.Id)
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>
    /// An active address of this cook the order may go to: the customer's own personal address, or a shared one (for
    /// the customer: their default or one of <paramref name="allowedShared"/>; for the cook, null: any). Anything else,
    /// another customer's or cook's included, is "not found" (SPEC "Mijoz manzili qanday tanlanadi").
    /// </summary>
    private async Task<Address?> FindAllowedAddressAsync(
        long addressId, CookCustomer customer, IReadOnlySet<long>? allowedShared, CancellationToken cancellationToken)
    {
        var address = await db.Addresses.AsNoTracking()
            .FirstOrDefaultAsync(row => row.Id == addressId && row.Active, cancellationToken);
        return address switch
        {
            null => null,
            { Kind: AddressKind.Personal } when address.CookCustomerId == customer.Id => address,
            { Kind: AddressKind.Shared } when allowedShared is null
                || allowedShared.Contains(address.Id)
                || customer.DefaultAddressId == address.Id => address,
            _ => null,
        };
    }

    /// <summary>Shared: the address's own fee; personal: the cook's default (<c>cooks.default_delivery_fee</c>).</summary>
    private async Task<long> DeliveryFeeAsync(Address address, CancellationToken cancellationToken) =>
        address.Kind == AddressKind.Shared
            ? AddressRules.DeliveryFee(address, 0)
            : AddressRules.DeliveryFee(address, await db.Cooks.Select(cook => cook.DefaultDeliveryFee).SingleAsync(cancellationToken));

    /// <summary>FOR SHARE: closing or editing the menu waits until this transaction ends. Raw SQL adds cook_id itself.</summary>
    private async Task<DailyMenu?> LockMenuAsync(long menuId, long cookId, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM daily_menus WHERE id = {menuId} AND cook_id = {cookId} FOR SHARE", cancellationToken);
        return await db.DailyMenus.AsNoTracking().FirstOrDefaultAsync(menu => menu.Id == menuId, cancellationToken);
    }

    /// <summary>Locks the menu (FOR SHARE), then the order (FOR UPDATE), and checks both are still editable.</summary>
    private async Task<(Order? Order, DailyMenu? Menu, OrderError? Error)> LockOrderAsync(
        long orderId, long cookId, CancellationToken cancellationToken, bool allowCancelled = false, bool allowClosedMenu = false)
    {
        var menuId = await db.Orders.Where(order => order.Id == orderId)
            .Select(order => (long?)order.MenuId)
            .FirstOrDefaultAsync(cancellationToken);
        if (menuId is null)
        {
            return (null, null, OrderError.OrderNotFound);
        }

        var menu = await LockMenuAsync(menuId.Value, cookId, cancellationToken);
        await db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM orders WHERE id = {orderId} AND cook_id = {cookId} FOR UPDATE", cancellationToken);
        var order = await db.Orders.FirstAsync(row => row.Id == orderId, cancellationToken);

        if (order.Status == OrderStatus.Cancelled && allowCancelled)
        {
            return (order, menu, null);
        }

        if (allowClosedMenu && menu?.Status == MenuStatus.Closed)
        {
            // Step 13 decision 9: an order on the way may still be cancelled or changed by the cook (the customer was
            // not in, refused it); a delivered one is final.
            return order.Status is OrderStatus.Accepted or OrderStatus.Preparing or OrderStatus.OnTheWay
                ? (order, menu, null)
                : (null, null, OrderError.OrderNotEditable);
        }

        if (order.Status != OrderStatus.Accepted)
        {
            return (null, null, OrderError.OrderNotEditable);
        }

        return CheckMenu(menu) is { } menuError ? (null, null, menuError) : (order, menu, null);
    }

    /// <summary>
    /// Today's price of every line's menu item, or null if any line is not on this menu. A hidden set component
    /// (<c>listed = false</c>, step 17) is not for sale alone.
    /// </summary>
    private async Task<Dictionary<long, long>?> MenuPricesAsync(
        long menuId, IReadOnlyList<OrderLine> lines, CancellationToken cancellationToken)
    {
        var ids = lines.Select(line => line.MenuItemId).ToList();
        var prices = await db.DailyMenuItems.AsNoTracking()
            .Where(item => item.MenuId == menuId && item.Listed && ids.Contains(item.Id))
            .ToDictionaryAsync(item => item.Id, item => item.Price, cancellationToken);
        return prices.Count == ids.Count ? prices : null;
    }

    private static void SetAmounts(Order order, IReadOnlyList<OrderLine> lines, Dictionary<long, long> prices, long deliveryFee)
    {
        order.Subtotal = lines.Sum(line => line.Qty * prices[line.MenuItemId]);
        order.DeliveryFee = deliveryFee;
        order.Discount = 0; // address bonuses are applied once, when the deadline closes the menu (step 7)
        order.Total = order.Subtotal + order.DeliveryFee - order.Discount;
    }

    /// <summary>
    /// After the close (step 10): new lines, but the delivery fee and discount the close gave the order stay (bonuses are
    /// applied once, SPEC "Bonuslar"); the discount is capped so the total never goes below zero. Never use
    /// <see cref="SetAmounts"/> here: it zeroes the discount.
    /// </summary>
    private static void SetAmountsAfterClose(Order order, IReadOnlyList<OrderLine> lines, Dictionary<long, long> prices)
    {
        order.Subtotal = lines.Sum(line => line.Qty * prices[line.MenuItemId]);
        order.Discount = Math.Min(order.Discount, order.Subtotal + order.DeliveryFee);
        order.Total = order.Subtotal + order.DeliveryFee - order.Discount;
    }

    private static IEnumerable<OrderItem> NewItems(Order order, IReadOnlyList<OrderLine> lines, Dictionary<long, long> prices) =>
        lines.Select(line => new OrderItem
        {
            CookId = order.CookId,
            OrderId = order.Id,
            MenuItemId = line.MenuItemId,
            Qty = line.Qty,
            UnitPrice = prices[line.MenuItemId],
            LineTotal = line.Qty * prices[line.MenuItemId],
        });

    /// <summary>
    /// Credit ("nasiya") only: the cook must allow it, and the customer's debt (<see cref="CustomerDebt"/>: ledger debt
    /// plus open credit orders not in the ledger yet) plus this order may not pass the customer's limit; over the limit
    /// the cook either blocks (<c>credit_block</c>) or only warns.
    /// </summary>
    private async Task<OrderResult> CheckCreditAsync(
        long cookCustomerId, long? creditLimit, Order order, long? exceptOrderId, CancellationToken cancellationToken)
    {
        if (order.PaymentMethod != OrderPaymentMethod.Credit)
        {
            return new OrderResult();
        }

        var cook = await db.Cooks.AsNoTracking()
            .Select(row => new { row.CreditAllowed, row.CreditBlock })
            .SingleAsync(cancellationToken);
        if (!cook.CreditAllowed)
        {
            return OrderResult.Fail(OrderError.CreditNotAllowed);
        }

        if (creditLimit is not long limit)
        {
            return new OrderResult();
        }

        var debt = (await CustomerDebt.ComputeAsync(db, cookCustomerId, exceptOrderId, cancellationToken)).Total + order.Total;
        if (debt <= limit)
        {
            return new OrderResult();
        }

        return cook.CreditBlock
            ? OrderResult.Fail(OrderError.CreditLimitExceeded)
            : new OrderResult { CreditLimitExceeded = true, CreditDebt = debt, CreditLimit = limit };
    }

    /// <summary>
    /// The refusal for rows that ran out: each order line taking one of them, in request order, with its reason (a set's
    /// own row: "set"; else the first of its dishes, in composition order, that ran out).
    /// </summary>
    private async Task<OrderResult> SoldOutAsync(
        long menuId, IReadOnlyCollection<long> rows, IReadOnlyList<OrderLine> lines, CancellationToken cancellationToken)
    {
        var pool = await MenuPool.LoadAsync(db, menuId, cancellationToken, ignoreTenant: true);
        var names = pool.Rows.ToDictionary(row => row.Id, row => row.Name);
        var refused = new List<SoldOutLine>();
        foreach (var line in lines)
        {
            var isSet = pool.Composition.SetRows.TryGetValue(line.MenuItemId, out var components);
            if (rows.Contains(line.MenuItemId))
            {
                refused.Add(new SoldOutLine(line.MenuItemId, isSet ? PortionPool.SetReason : null));
            }
            else if (isSet && components!.Select(component => (long?)pool.Composition.DishRows[component.DishId]).FirstOrDefault(row => rows.Contains(row!.Value)) is long row)
            {
                refused.Add(new SoldOutLine(line.MenuItemId, names[row]));
            }
        }

        return new OrderResult { Error = OrderError.SoldOut, SoldOutMenuItemIds = [.. refused.Select(line => line.MenuItemId)], SoldOutLines = refused };
    }

    /// <summary>
    /// Moves <c>sold_count</c> by each line delta, expanded through the shared pool (step 17: a set line also moves each
    /// component's row, qty × the dish's count in the set; all deltas summed per row), in menu item order: a positive
    /// delta is taken only if the row is not marked sold out and stays within its limit (one atomic UPDATE); a negative
    /// one is released. Returns the rows whose portions did not fit; the caller then rolls the transaction back. Raw SQL
    /// adds cook_id itself. The composition is read by menu id (already this cook's, locked by the caller).
    /// </summary>
    private async Task<List<long>> TakePortionsAsync(
        long menuId, IEnumerable<(long MenuItemId, int Qty)> lineDeltas, long cookId, CancellationToken cancellationToken)
    {
        var composition = await MenuPool.CompositionAsync(db, menuId, cancellationToken, ignoreTenant: true);
        var soldOut = new List<long>();
        foreach (var (menuItemId, qty) in PortionPool.Expand(lineDeltas, composition))
        {
            if (qty > 0)
            {
                var taken = await db.Database.ExecuteSqlAsync(
                    $"""
                    UPDATE daily_menu_items SET sold_count = sold_count + {qty}
                    WHERE id = {menuItemId} AND cook_id = {cookId} AND menu_id = {menuId} AND NOT sold_out
                      AND (portion_limit IS NULL OR sold_count + {qty} <= portion_limit)
                    """,
                    cancellationToken);
                if (taken == 0)
                {
                    soldOut.Add(menuItemId);
                }
            }
            else if (qty < 0)
            {
                var released = await db.Database.ExecuteSqlAsync(
                    $"""
                    UPDATE daily_menu_items SET sold_count = sold_count - {-qty}
                    WHERE id = {menuItemId} AND cook_id = {cookId} AND menu_id = {menuId} AND sold_count >= {-qty}
                    """,
                    cancellationToken);
                if (released == 0)
                {
                    throw new InvalidOperationException($"Menu item {menuItemId} has fewer sold portions than its orders hold.");
                }
            }
        }

        return soldOut;
    }
}
