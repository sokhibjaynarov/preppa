using Microsoft.EntityFrameworkCore;
using Npgsql;
using Preppa.Domain.Cooks;
using Preppa.Domain.Delivery;
using Preppa.Domain.Finance;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Users;

namespace Preppa.Infrastructure.Orders;

/// <summary>
/// The one place orders are placed, for the cook panel and (step 6) the customer's Mini App; they are changed in
/// <see cref="OrderChanges"/> and cancelled in <see cref="OrderCancellation"/>, with the locks of <see cref="OrderLocks"/>.
/// Rules (SPEC "Kunlik buyurtma jarayoni", "Texnik talablar"):
/// the server checks the deadline; portions are taken with one atomic UPDATE per line; the order, its lines and
/// <c>sold_count</c> change in one transaction; a repeated <c>client_request_id</c> returns the same order, and names it
/// when the repeat asks for something else; a customer has at most one live order per menu.
/// </summary>
public sealed class OrderPlacement(PreppaDbContext db, TimeProvider clock)
{
    private const string UniqueViolation = "23505";
    private const string ClientRequestIdIndex = "ix_orders_client_request_id";
    private const string LiveOrderIndex = "ix_orders_menu_id_cook_customer_id";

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
        if (request.ClientRequestId == Guid.Empty || !OrderInput.IsValid(request.Lines, request.Comment) || !OrderInput.ValidManualFee(request.ManualDeliveryFee))
        {
            return OrderResult.Fail(OrderError.InvalidRequest);
        }

        var cookId = OrderLocks.CookId(db);
        if (await FindByRequestIdAsync(request.ClientRequestId, cancellationToken) is { } repeated)
        {
            return await RepeatAsync(request, repeated, cancellationToken);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            await CustomerLock.TakeAsync(db, request.CookCustomerId, cancellationToken);
            var menu = await OrderLocks.LockMenuAsync(db, request.MenuId, cookId, cancellationToken);
            var late = request.AllowClosedMenu && menu?.Status == MenuStatus.Closed;
            if (!late && OrderLocks.CheckMenu(menu, clock) is { } menuError)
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

                address = await OrderDelivery.FindAllowedAddressAsync(db, addressId, customer, request.AllowedSharedAddressIds, cancellationToken);
                if (address is null)
                {
                    return OrderResult.Fail(OrderError.AddressNotFound);
                }
            }

            if (await LiveOrderIdAsync(menu!.Id, customer.Id, cancellationToken) is long existingId)
            {
                return await RepeatOrConflictAsync(request, existingId, cancellationToken);
            }

            var prices = await OrderLines.MenuPricesAsync(db, menu.Id, request.Lines, cancellationToken);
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
                Comment = OrderInput.NormalizeComment(request.Comment),
                CreatedBy = request.CreatedBy,
                ClientRequestId = request.ClientRequestId,
                Source = request.Source,
                Status = late ? OrderStatus.Preparing : OrderStatus.Accepted,
            };
            var delivery = OrderDelivery.Quote(
                await OrderDelivery.TermsAsync(db, cancellationToken), request.Pickup, address?.Lat, address?.Lng, request.Lines, prices, request.ManualDeliveryFee);
            if (OrderDelivery.Refusal(delivery.Quote) is { } refused)
            {
                return OrderResult.Fail(refused);
            }

            OrderDelivery.SetDelivery(order, delivery, address);
            OrderLines.SetAmounts(order, request.Lines, prices, order.DeliveryFee);
            if (request.Expected is { } expected && expected != OrderCost.Of(order))
            {
                return new OrderResult { Error = OrderError.CostChanged, Cost = OrderCost.Of(order) };
            }

            var soldOut = await OrderLines.TakePortionsAsync(
                db, menu.Id, request.Lines.Select(line => (line.MenuItemId, line.Qty)), cookId, cancellationToken);
            if (soldOut.Count > 0)
            {
                await transaction.RollbackAsync(cancellationToken);

                // The portions may have gone to this very order: a repeat sent while the first request was still being
                // saved waited here for its portions. It gets the answer it would get a moment later.
                return await PlacedMeanwhileAsync(request, cancellationToken)
                    ?? await OrderLines.SoldOutAsync(db, menu.Id, soldOut, request.Lines, cancellationToken);
            }

            db.Orders.Add(order);
            await db.SaveChangesAsync(cancellationToken);
            await OrderLines.AddLinesAsync(db, order, request.Lines, prices, kept: null, cancellationToken);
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
    /// instead, and the person sees what was really sent and changes it there. An order cancelled since is no answer to the
    /// same request either (nobody will cook it): it cannot be changed, and its id places no other one.
    /// </summary>
    private async Task<OrderResult> RepeatAsync(PlaceOrderRequest request, Order placed, CancellationToken cancellationToken)
    {
        var cancelled = placed.Status == OrderStatus.Cancelled;
        if (!cancelled && await AsksForAsync(request, placed, cancellationToken))
        {
            return new OrderResult { Order = placed };
        }

        var existingId = cancelled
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
            || placed.Comment != OrderInput.NormalizeComment(request.Comment))
        {
            return false;
        }

        var takesTypedFee = false;
        if (request is { Pickup: false, ManualDeliveryFee: not null })
        {
            var terms = await OrderDelivery.TermsAsync(db, cancellationToken);
            var point = AddressSnapshot.Parse(placed.AddressSnapshot);
            takesTypedFee = DeliveryRules.TakesTypedFee(terms, DeliveryRules.DistanceKm(terms, point?.Lat, point?.Lng));
        }

        var asChange = new ChangeOrderRequest(request.AddressId, request.Lines, request.PaymentMethod, request.Comment)
        {
            Pickup = request.Pickup,
            ManualDeliveryFee = request.ManualDeliveryFee,
        };
        var items = await db.OrderItems.AsNoTracking().Where(item => item.OrderId == placed.Id).ToListAsync(cancellationToken);
        return !OrderChangeRules.NeedsNewFee(placed, OrderChanges.ChangeOf(asChange, items), takesTypedFee);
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

    private Task<Order?> FindByRequestIdAsync(Guid clientRequestId, CancellationToken cancellationToken) =>
        db.Orders.AsNoTracking().FirstOrDefaultAsync(order => order.ClientRequestId == clientRequestId, cancellationToken);

    private Task<long?> LiveOrderIdAsync(long menuId, long cookCustomerId, CancellationToken cancellationToken) =>
        db.Orders.AsNoTracking()
            .Where(order => order.MenuId == menuId && order.CookCustomerId == cookCustomerId
                && order.Status != OrderStatus.Cancelled)
            .Select(order => (long?)order.Id)
            .FirstOrDefaultAsync(cancellationToken);
}
