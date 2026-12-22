using Microsoft.EntityFrameworkCore;
using Npgsql;
using Preppa.Domain;
using Preppa.Domain.Cooks;
using Preppa.Domain.Delivery;
using Preppa.Domain.Finance;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;
using Preppa.Domain.Platform;
using Preppa.Infrastructure.Audit;
using Preppa.Infrastructure.Menus;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Users;

namespace Preppa.Infrastructure.Orders;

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
    long? AddressId,
    IReadOnlyList<OrderLine> Lines,
    OrderPaymentMethod PaymentMethod,
    string? Comment,
    long CreatedBy)
{
    /// <summary>
    /// The cook's late phone order (SPEC "Qoidalar", step 7): also accepted on a closed (not yet delivered) menu, until the
    /// end of the next day (<see cref="OrderChangeRules.MayStillAdd"/>); its ledger charge is written at once.
    /// </summary>
    public bool AllowClosedMenu { get; init; }

    /// <inheritdoc cref="ChangeOrderRequest.Pickup"/>
    public bool Pickup { get; init; }

    /// <inheritdoc cref="ChangeOrderRequest.ManualDeliveryFee"/>
    public long? ManualDeliveryFee { get; init; }

    /// <inheritdoc cref="ChangeOrderRequest.AllowedSharedAddressIds"/>
    public IReadOnlySet<long>? AllowedSharedAddressIds { get; init; }
}

public sealed record ChangeOrderRequest(
    long? AddressId,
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

    /// <summary>The customer picks the order up (19-qadam): no address, no fee; the cook must offer pickup.</summary>
    public bool Pickup { get; init; }

    /// <summary>
    /// The cook's phone order only: the fee typed for an address without a map point in distance mode (0 – 1 000 000).
    /// </summary>
    public long? ManualDeliveryFee { get; init; }

    /// <summary>
    /// The <see cref="OrderVersion"/> the form was opened with: another one now is <see cref="OrderError.OrderChanged"/>.
    /// Null (an app opened before the release): not checked.
    /// </summary>
    public string? ExpectedVersion { get; init; }
}

public enum OrderError
{
    /// <summary>No client_request_id, no lines, a duplicate line, a quantity outside 1–99, or a comment that is too long.</summary>
    InvalidRequest,
    MenuNotFound,
    MenuNotOpen,
    DeadlinePassed,

    /// <summary>The menu closed too long ago for the cook to add, change or cancel its orders (<see cref="OrderChangeRules"/>).</summary>
    MenuFinished,
    CustomerNotFound,

    /// <summary>The customer's data was erased (<see cref="CustomerEraser"/>): their orders are only history.</summary>
    CustomerForgotten,
    AddressNotFound,
    ItemNotOnMenu,

    /// <summary>A line's portions ran out, or the cook marked the dish "tugadi".</summary>
    SoldOut,

    /// <summary>The customer already has a live order for this menu (<see cref="OrderResult.ExistingOrderId"/>).</summary>
    AlreadyOrdered,

    /// <summary>
    /// The client_request_id belongs to an order this tenant cannot see, or to one that was cancelled since and is not what
    /// this request asks for: the next try needs a new id.
    /// </summary>
    RequestIdInUse,
    OrderNotFound,

    /// <summary>The order is cancelled or already past "accepted".</summary>
    OrderNotEditable,

    /// <summary>
    /// The order is not what the form showed any more (<see cref="ChangeOrderRequest.ExpectedVersion"/>): somebody else
    /// changed it, or its menu closed.
    /// </summary>
    OrderChanged,

    /// <summary>After the close the address (and so the delivery fee) cannot change (step 10, decision 6).</summary>
    OrderAddressLocked,

    /// <summary>Step 16: the cook confirmed the order's card receipt; the customer can no longer change or cancel it.</summary>
    ReceiptConfirmed,

    /// <summary>19-qadam: the address is farther from the kitchen than the cook delivers.</summary>
    OutsideRadius,

    /// <summary>Pickup asked for, but the cook does not offer it.</summary>
    PickupUnavailable,

    /// <summary>A delivery without an address.</summary>
    AddressRequired,

    /// <summary>After the close, delivery and pickup cannot be swapped (the fee stays as it was).</summary>
    OrderFulfillmentLocked,

    /// <summary>Distance mode and an address without a map point: the cook types the fee.</summary>
    DeliveryPointRequired,

    /// <summary>"Tayyor" is for pickup orders only.</summary>
    OrderNotPickup,

    /// <summary>"Tayyor"/"Berildi" only once the menu closed (the order is being prepared or on its way).</summary>
    OrderNotPreparing,

    /// <summary>A delivery is marked delivered by the courier's list, not by "Berildi".</summary>
    OrderNeedsCourier,
}

public sealed record OrderResult
{
    public Order? Order { get; init; }

    /// <summary>False when an earlier request with the same client_request_id already created the order.</summary>
    public bool Created { get; init; }

    public OrderError? Error { get; init; }

    public long? ExistingOrderId { get; init; }

    /// <summary>The order lines (menu item ids, in request order) refused for portions; a set line when any of its dishes ran out.</summary>
    public IReadOnlyList<long> SoldOutMenuItemIds { get; init; } = [];

    /// <summary><see cref="SoldOutMenuItemIds"/> with the reason of each (step 17).</summary>
    public IReadOnlyList<SoldOutLine> SoldOutLines { get; init; } = [];

    /// <summary>Placed or cancelled on a closed menu (after the deadline summary): the cook gets a separate note.</summary>
    public bool AfterClose { get; init; }

    /// <summary>
    /// The order's total before a change the customer is told about (old → new) when it moves it: one after the close
    /// (step 10), and one before it of an order whose card receipt the cook confirmed. Null: nobody is told.
    /// </summary>
    public long? PreviousTotal { get; init; }

    /// <summary>
    /// Goes back to the customer with this cancel or edit; 0 when nothing was paid over the total. After the close it is
    /// this one's <c>refund</c> ledger entry; before it, all that a confirmed receipt covers over the new total (the close
    /// writes the payment and the refund).
    /// </summary>
    public long Refunded { get; init; }

    /// <summary>"Tayyor"/"Berildi": false when the order already was (a repeated tap sends nothing).</summary>
    public bool Changed { get; init; }

    internal static OrderResult Fail(OrderError error) => new() { Error = error };
}

/// <summary>
/// The one place orders are placed, changed and cancelled, for the cook panel and (step 6) the customer's Mini App.
/// Rules (SPEC "Kunlik buyurtma jarayoni", "Texnik talablar"):
/// the server checks the deadline; portions are taken with one atomic UPDATE per line; the order, its lines and
/// <c>sold_count</c> change in one transaction; a repeated <c>client_request_id</c> returns the same order, and names it
/// when the repeat asks for something else; a customer has at most one live order per menu.
/// Locks are always taken customer first (<see cref="CustomerLock"/>), then menu (FOR SHARE), then order (FOR UPDATE), then
/// menu items in id order, so closing a menu (FOR UPDATE on the menu) and erasing a customer wait for in-flight orders and
/// nothing deadlocks.
/// </summary>
public sealed class OrderService(PreppaDbContext db, TimeProvider clock)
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
        if (request.ClientRequestId == Guid.Empty || !IsValid(request.Lines, request.Comment) || !ValidManualFee(request.ManualDeliveryFee))
        {
            return OrderResult.Fail(OrderError.InvalidRequest);
        }

        var cookId = CookId;
        if (await FindByRequestIdAsync(request.ClientRequestId, cancellationToken) is { } repeated)
        {
            return await RepeatAsync(request, repeated, cancellationToken);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            await CustomerLock.TakeAsync(db, request.CookCustomerId, cancellationToken);
            var menu = await LockMenuAsync(request.MenuId, cookId, cancellationToken);
            var late = request.AllowClosedMenu && menu?.Status == MenuStatus.Closed;
            if (!late && CheckMenu(menu) is { } menuError)
            {
                return OrderResult.Fail(menuError);
            }

            if (late && !OrderChangeRules.MayStillAdd(menu!.Date, clock.GetUtcNow()))
            {
                return OrderResult.Fail(OrderError.MenuFinished);
            }

            var customer = await db.CookCustomers.AsNoTracking()
                .FirstOrDefaultAsync(row => row.Id == request.CookCustomerId, cancellationToken);
            if (customer is null)
            {
                return OrderResult.Fail(OrderError.CustomerNotFound);
            }

            if (await ForgottenCustomers.IsForgottenAsync(db, customer.Id, cancellationToken))
            {
                return OrderResult.Fail(OrderError.CustomerForgotten);
            }

            Address? address = null;
            if (!request.Pickup)
            {
                if (request.AddressId is not long addressId)
                {
                    return OrderResult.Fail(OrderError.AddressRequired);
                }

                address = await FindAllowedAddressAsync(addressId, customer, request.AllowedSharedAddressIds, cancellationToken);
                if (address is null)
                {
                    return OrderResult.Fail(OrderError.AddressNotFound);
                }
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
                PaymentMethod = request.PaymentMethod,
                Comment = NormalizeComment(request.Comment),
                CreatedBy = request.CreatedBy,
                ClientRequestId = request.ClientRequestId,
                Status = late ? OrderStatus.Preparing : OrderStatus.Accepted,
            };
            var delivery = Quote(
                await TermsAsync(cancellationToken), request.Pickup, address?.Lat, address?.Lng, request.Lines, prices, request.ManualDeliveryFee);
            if (Refusal(delivery.Quote) is { } refused)
            {
                return OrderResult.Fail(refused);
            }

            SetDelivery(order, delivery, address);
            SetAmounts(order, request.Lines, prices, order.DeliveryFee);

            var soldOut = await TakePortionsAsync(
                menu.Id, request.Lines.Select(line => (line.MenuItemId, line.Qty)), cookId, cancellationToken);
            if (soldOut.Count > 0)
            {
                await transaction.RollbackAsync(cancellationToken);

                // The portions may have gone to this very order: a repeat sent while the first request was still being
                // saved waited here for its portions. It gets the answer it would get a moment later.
                return await PlacedMeanwhileAsync(request, cancellationToken)
                    ?? await SoldOutAsync(menu.Id, soldOut, request.Lines, cancellationToken);
            }

            db.Orders.Add(order);
            await db.SaveChangesAsync(cancellationToken);
            await AddLinesAsync(order, request.Lines, prices, kept: null, cancellationToken);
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

            var result = new OrderResult { Order = order, Created = true, AfterClose = late };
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
                    ? await RepeatAsync(request, winner, cancellationToken)
                    : OrderResult.Fail(OrderError.RequestIdInUse);
        }
    }

    /// <summary>
    /// The answer to a client_request_id that has an order already, on every path that finds one: that order again when it
    /// is what this request asks for. Anything else is a cart changed after an answer that was lost, so the order is named
    /// instead, and the person sees what was really sent and changes it there.
    /// </summary>
    private async Task<OrderResult> RepeatAsync(PlaceOrderRequest request, Order placed, CancellationToken cancellationToken)
    {
        if (await AsksForAsync(request, placed, cancellationToken))
        {
            return new OrderResult { Order = placed };
        }

        // An order cancelled since cannot be changed, and its id places no other one.
        var existingId = placed.Status == OrderStatus.Cancelled
            ? await LiveOrderIdAsync(request.MenuId, request.CookCustomerId, cancellationToken)
            : placed.Id;
        return existingId is null
            ? OrderResult.Fail(OrderError.RequestIdInUse)
            : new OrderResult { Error = OrderError.AlreadyOrdered, ExistingOrderId = existingId };
    }

    /// <summary>Whether the request asks for the order as it is stored, i.e. sent as a change it would change nothing.</summary>
    private async Task<bool> AsksForAsync(PlaceOrderRequest request, Order placed, CancellationToken cancellationToken)
    {
        if (placed.MenuId != request.MenuId
            || placed.CookCustomerId != request.CookCustomerId
            || placed.PaymentMethod != request.PaymentMethod
            || placed.Comment != NormalizeComment(request.Comment))
        {
            return false;
        }

        var takesTypedFee = false;
        if (request is { Pickup: false, ManualDeliveryFee: not null })
        {
            var terms = await TermsAsync(cancellationToken);
            var point = AddressSnapshot.Parse(placed.AddressSnapshot);
            takesTypedFee = DeliveryRules.TakesTypedFee(terms, DeliveryRules.DistanceKm(terms, point?.Lat, point?.Lng));
        }

        var asChange = new ChangeOrderRequest(request.AddressId, request.Lines, request.PaymentMethod, request.Comment)
        {
            Pickup = request.Pickup,
            ManualDeliveryFee = request.ManualDeliveryFee,
        };
        var items = await db.OrderItems.AsNoTracking().Where(item => item.OrderId == placed.Id).ToListAsync(cancellationToken);
        return !OrderChangeRules.NeedsNewFee(placed, ChangeOf(asChange, items), takesTypedFee);
    }

    /// <summary>
    /// The customer already has a live order: if a parallel request with this client_request_id created it,
    /// this is a repeat (<see cref="RepeatAsync"/>); otherwise it is a conflict naming the existing order.
    /// </summary>
    private async Task<OrderResult> RepeatOrConflictAsync(
        PlaceOrderRequest request, long? existingOrderId, CancellationToken cancellationToken)
    {
        if (await FindByRequestIdAsync(request.ClientRequestId, cancellationToken) is { } repeated)
        {
            return await RepeatAsync(request, repeated, cancellationToken);
        }

        return new OrderResult { Error = OrderError.AlreadyOrdered, ExistingOrderId = existingOrderId };
    }

    /// <summary>
    /// What a parallel request placed while this one waited for portions, answered as the checks before the portions do:
    /// the order of this client_request_id (a repeat), or the customer's other live order (a conflict). Null: neither.
    /// </summary>
    private async Task<OrderResult?> PlacedMeanwhileAsync(PlaceOrderRequest request, CancellationToken cancellationToken)
    {
        if (await FindByRequestIdAsync(request.ClientRequestId, cancellationToken) is { } repeated)
        {
            return await RepeatAsync(request, repeated, cancellationToken);
        }

        return await LiveOrderIdAsync(request.MenuId, request.CookCustomerId, cancellationToken) is long existingId
            ? new OrderResult { Error = OrderError.AlreadyOrdered, ExistingOrderId = existingId }
            : null;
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
        if (!IsValid(request.Lines, request.Comment) || !ValidManualFee(request.ManualDeliveryFee))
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
                address = await FindAllowedAddressAsync(addressId, customer, request.AllowedSharedAddressIds, cancellationToken);
                if (address is null)
                {
                    return OrderResult.Fail(OrderError.AddressNotFound);
                }
            }
        }

        var prices = await MenuPricesAsync(menu!.Id, request.Lines, cancellationToken);
        if (prices is null)
        {
            db.ChangeTracker.Clear();
            return OrderResult.Fail(OrderError.ItemNotOnMenu);
        }

        // The same address: its point as copied on the order.
        var point = address is null && !request.Pickup ? AddressSnapshot.Parse(order.AddressSnapshot) : null;
        var (lat, lng) = (address?.Lat ?? point?.Lat, address?.Lng ?? point?.Lng);
        var terms = await TermsAsync(cancellationToken);
        if (OrderChangeRules.NeedsNewFee(order, change, DeliveryRules.TakesTypedFee(terms, DeliveryRules.DistanceKm(terms, lat, lng))))
        {
            // A fee the cook typed stays unless a new one is typed or the order goes elsewhere.
            var typedFee = request.ManualDeliveryFee ?? (moves ? null : order.DeliveryFee);
            var delivery = Quote(terms, request.Pickup, lat, lng, request.Lines, prices, typedFee);
            if (Refusal(delivery.Quote) is { } refused)
            {
                db.ChangeTracker.Clear();
                return OrderResult.Fail(refused);
            }

            SetDelivery(order, delivery, address);
        }

        var previousTotal = order.Total;
        order.PaymentMethod = request.PaymentMethod;
        order.Comment = NormalizeComment(request.Comment);
        SetAmounts(order, request.Lines, prices, order.DeliveryFee);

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

        var soldOut = await TakePortionsAsync(menu.Id, deltas, cookId, cancellationToken);
        if (soldOut.Count > 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            db.ChangeTracker.Clear();
            return await SoldOutAsync(menu.Id, soldOut, request.Lines, cancellationToken);
        }

        var kept = await RemoveLinesAsync(oldItems, cancellationToken);
        await AddLinesAsync(order, request.Lines, prices, kept, cancellationToken);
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

        var prices = await MenuPricesAsync(menu.Id, request.Lines, cancellationToken);
        if (prices is null)
        {
            db.ChangeTracker.Clear();
            return OrderResult.Fail(OrderError.ItemNotOnMenu);
        }

        var previous = order.Total;
        order.PaymentMethod = request.PaymentMethod;
        order.Comment = NormalizeComment(request.Comment);
        SetAmountsAfterClose(order, request.Lines, prices);
        var delta = order.Total - previous;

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

        var kept = await RemoveLinesAsync(oldItems, cancellationToken);
        await AddLinesAsync(order, request.Lines, prices, kept, cancellationToken);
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
        var cookId = CookId;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var menuId = await db.Orders.Where(order => order.Id == orderId).Select(order => (long?)order.MenuId).FirstOrDefaultAsync(cancellationToken);
        if (menuId is null)
        {
            return OrderResult.Fail(OrderError.OrderNotFound);
        }

        await LockMenuAsync(menuId.Value, cookId, cancellationToken);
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

    private static string? NormalizeComment(string? comment) => SingleLine.Of(comment);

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

    private sealed record Delivery(DeliveryQuote Quote, DeliveryTerms Terms);

    /// <summary>
    /// The fee from the cook's terms (<see cref="DeliveryRules.Quote"/>, 19-qadam). The distance is from the kitchen to the
    /// address point, rounded to 0.1 km; kept on the order only when the terms use it.
    /// </summary>
    private static Delivery Quote(
        DeliveryTerms terms, bool pickup, double? lat, double? lng, IReadOnlyList<OrderLine> lines, Dictionary<long, long> prices, long? manualFee)
    {
        var km = DeliveryRules.UsesDistance(terms) ? DeliveryRules.DistanceKm(terms, lat, lng) : null;
        var subtotal = lines.Sum(line => line.Qty * prices[line.MenuItemId]);
        var request = new DeliveryRequest(pickup, km, subtotal, DeliveryRules.Portions(lines.Select(line => line.Qty)), manualFee);
        return new Delivery(DeliveryRules.Quote(terms, request), terms);
    }

    /// <summary>The cook's terms as they are now; a missing row is fixed 0.</summary>
    private async Task<DeliveryTerms> TermsAsync(CancellationToken cancellationToken) =>
        await db.DeliveryTerms.AsNoTracking().FirstOrDefaultAsync(cancellationToken) ?? DeliveryTerms.Default(CookId);

    /// <summary>The request next to the order's lines as they are: what <see cref="OrderChangeRules"/> decides on.</summary>
    private static OrderChange ChangeOf(ChangeOrderRequest request, IReadOnlyList<OrderItem> oldItems) => new(
        request.Pickup,
        request.AddressId,
        LinesChanged: !oldItems.Select(item => (item.MenuItemId, item.Qty)).OrderBy(line => line.MenuItemId)
            .SequenceEqual(request.Lines.Select(line => (line.MenuItemId, line.Qty)).OrderBy(line => line.MenuItemId)),
        request.ManualDeliveryFee);

    private static OrderError? Refusal(DeliveryQuote quote) => quote.Kind switch
    {
        DeliveryQuoteKind.Outside => OrderError.OutsideRadius,
        DeliveryQuoteKind.NeedsPoint => OrderError.DeliveryPointRequired,
        DeliveryQuoteKind.PickupUnavailable => OrderError.PickupUnavailable,
        _ => null,
    };

    /// <summary>
    /// Writes the quote on the order. A new address replaces the address and its copy; pickup clears the address and
    /// copies the cook's pickup place (public, so a shared kind) into the snapshot that lists and messages read.
    /// </summary>
    private static void SetDelivery(Order order, Delivery delivery, Address? address)
    {
        var quote = delivery.Quote;
        order.Fulfillment = quote.Fulfillment;
        order.DeliveryFee = quote.Fee;
        order.DeliveryKm = quote.DistanceKm;
        order.CustomerPaysDriver = quote.CustomerPaysDriver;
        if (quote.Fulfillment == OrderFulfillment.Pickup)
        {
            order.AddressId = null;
            order.AddressSnapshot = PickupSnapshot(delivery.Terms).ToJson();
        }
        else
        {
            order.ReadyAt = null;
            if (address is not null)
            {
                order.AddressId = address.Id;
                order.AddressSnapshot = AddressSnapshot.From(address).ToJson();
            }
        }
    }

    /// <summary>The cook's pickup place as an order's address copy.</summary>
    public static AddressSnapshot PickupSnapshot(DeliveryTerms terms) =>
        new(AddressKind.Shared, terms.PickupText ?? "", terms.PickupLat, terms.PickupLng, null, null, null, null, terms.PickupLandmark, terms.PickupNote, null, null);

    private static bool ValidManualFee(long? fee) => fee is null or >= 0 and <= DeliveryRules.MaxFee;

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

        return !afterClose && CheckMenu(menu) is { } menuError ? (null, null, menuError) : (order, menu, null);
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
        order.Discount = 0; // kept for old orders' history (the address bonuses were removed in 19-qadam)
        order.Total = order.Subtotal + order.DeliveryFee - order.Discount;
    }

    /// <summary>
    /// After the close (step 10): new lines, but the delivery fee stays (frozen, 19-qadam) and an old order's discount
    /// is capped so the total never goes below zero. Never use <see cref="SetAmounts"/> here: it zeroes the discount.
    /// </summary>
    private static void SetAmountsAfterClose(Order order, IReadOnlyList<OrderLine> lines, Dictionary<long, long> prices)
    {
        order.Subtotal = lines.Sum(line => line.Qty * prices[line.MenuItemId]);
        order.Discount = Math.Min(order.Discount, order.Subtotal + order.DeliveryFee);
        order.Total = order.Subtotal + order.DeliveryFee - order.Discount;
    }

    /// <summary>
    /// Writes the order's lines and (cook bonuses, SPEC 2026-12-16 §1.14) each line's copy of its menu row's bonuses, by
    /// name, in the cook's order. A line whose menu row was on the order before keeps its earlier copy
    /// (<paramref name="kept"/>); a new line takes the menu row's bonuses as they are now. The lines are saved (their
    /// ids are needed); the copies are added for the caller's next save.
    /// </summary>
    private async Task AddLinesAsync(
        Order order,
        IReadOnlyList<OrderLine> lines,
        Dictionary<long, long> prices,
        IReadOnlyDictionary<long, List<OrderItemBonus>>? kept,
        CancellationToken cancellationToken)
    {
        var items = NewItems(order, lines, prices).ToList();
        db.OrderItems.AddRange(items);
        await db.SaveChangesAsync(cancellationToken);

        var fresh = items.Select(item => item.MenuItemId).Where(id => kept is null || !kept.ContainsKey(id)).Distinct().ToList();
        var current = fresh.Count == 0
            ? []
            : (await db.MenuItemBonuses.AsNoTracking()
                .Where(link => fresh.Contains(link.MenuItemId))
                .Join(db.BonusItems.AsNoTracking(), link => link.BonusItemId, bonus => bonus.Id, (link, bonus) => new
                {
                    link.MenuItemId, link.BonusItemId, bonus.Name, link.Position,
                })
                .ToListAsync(cancellationToken))
            .Select(row => (row.MenuItemId, Copy: new OrderItemBonus { Name = row.Name, BonusItemId = row.BonusItemId, Position = row.Position }))
            .ToList();
        foreach (var item in items)
        {
            var copies = kept is not null && kept.TryGetValue(item.MenuItemId, out var earlier)
                ? earlier
                : current.Where(row => row.MenuItemId == item.MenuItemId).Select(row => row.Copy).ToList();
            db.OrderItemBonuses.AddRange(copies.OrderBy(copy => copy.Position).Select(copy => new OrderItemBonus
            {
                CookId = order.CookId,
                OrderItemId = item.Id,
                BonusItemId = copy.BonusItemId,
                Name = copy.Name,
                Position = copy.Position,
            }));
        }
    }

    /// <summary>
    /// Removes an order's lines (a change rewrites them) and their bonus copies first (foreign keys are Restrict); returns
    /// each removed line's copy by menu row, so a line that stays keeps it (an empty list: it had none).
    /// </summary>
    private async Task<Dictionary<long, List<OrderItemBonus>>> RemoveLinesAsync(List<OrderItem> oldItems, CancellationToken cancellationToken)
    {
        var ids = oldItems.Select(item => item.Id).ToList();
        var copies = await db.OrderItemBonuses.AsNoTracking().Where(copy => ids.Contains(copy.OrderItemId)).ToListAsync(cancellationToken);
        var kept = oldItems.GroupBy(item => item.MenuItemId).ToDictionary(
            group => group.Key,
            group => copies.Where(copy => group.Any(item => item.Id == copy.OrderItemId)).ToList());
        if (copies.Count > 0)
        {
            await db.OrderItemBonuses.Where(copy => ids.Contains(copy.OrderItemId)).ExecuteDeleteAsync(cancellationToken);
        }

        db.OrderItems.RemoveRange(oldItems);
        return kept;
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
