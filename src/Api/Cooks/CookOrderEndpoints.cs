using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Addresses;
using Preppa.Api.Auth;
using Preppa.Api.Deadlines;
using Preppa.Api.Telegram;
using Preppa.Api.Telegram.Outbox;
using Preppa.Domain.Cooks;
using Preppa.Domain.Finance;
using Preppa.Domain.Orders;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Orders;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Api.Cooks;

public sealed record OrderLineRequest(long MenuItemId, int Qty);

/// <param name="AddressId">Null: the customer's own address (none for pickup).</param>
/// <param name="Fulfillment"><c>pickup</c>: the customer picks it up (19-qadam); anything else is a delivery by the cook's terms.</param>
/// <param name="DeliveryFee">The fee typed for an address without a map point in distance mode; otherwise ignored.</param>
public sealed record CookPlaceOrderRequest(
    Guid ClientRequestId, long CookCustomerId, long? AddressId, List<OrderLineRequest>? Items,
    OrderPaymentMethod PaymentMethod, string? Comment, OrderFulfillment? Fulfillment = null, long? DeliveryFee = null);

/// <param name="AddressId">Null with pickup.</param>
/// <param name="ExpectedVersion">The <see cref="CookOrderDetail.Version"/> the form was opened with; another one now is 409 <c>order_changed</c>. Null: not checked.</param>
public sealed record CookChangeOrderRequest(
    long? AddressId, List<OrderLineRequest>? Items, OrderPaymentMethod PaymentMethod, string? Comment,
    OrderFulfillment? Fulfillment = null, long? DeliveryFee = null, string? ExpectedVersion = null);

/// <param name="Name">The dish's or (step 17) the set's name.</param>
/// <param name="Components">A set line's composition (the menu's copy); null on a dish line.</param>
public sealed record OrderItemResponse(
    long MenuItemId, string Name, int Qty, long UnitPrice, long LineTotal,
    MenuItemKind Kind = MenuItemKind.Dish, long? SetId = null, List<MenuSetComponentResponse>? Components = null, List<string>? Bonuses = null);

/// <param name="CustomerPhone">Masked for a support admin acting as the cook (<see cref="CookViewer.Phone"/>).</param>
/// <param name="AddressName">Null when <see cref="CookOrderAddress.Hidden"/> (an admin acting as the cook, a personal address).</param>
/// <param name="Paid">Paid on the order so far, from the ledger (payments less refunds); never above <paramref name="Total"/>.</param>
/// <param name="Receipt">Step 16: the state of the order's newest card receipt (the list badge); null: none sent.</param>
/// <param name="ReceiptPaid">
/// Step 16: paid through a card receipt the cook confirmed before the close, not in the ledger yet (<c>MenuCloser</c>
/// writes it): what cancelling the order now gives back to the customer. 0 otherwise.
/// </param>
/// <param name="AddressId">Null for a pickup order (its <paramref name="Address"/> is the pickup place).</param>
/// <param name="Fulfillment">Delivery, taxi or pickup (19-qadam).</param>
/// <param name="DeliveryKm">Straight-line km from the kitchen at order time, when the terms used it.</param>
/// <param name="CustomerPaysDriver">Taxi: the customer pays the driver; false on a free taxi (the cook pays).</param>
/// <param name="ReadyAt">Pickup: when the cook said "Tayyor".</param>
/// <param name="CanChange">
/// The cook may change or cancel it now (<see cref="OrderChangeRules.CookCanChange"/>): not a delivered or cancelled one, nor
/// one of a menu that ended more than seven days ago, nor one of a customer whose data was erased. The panel hides the buttons.
/// </param>
/// <param name="Version">What an edit sends back as <c>expectedVersion</c> (<see cref="OrderVersion"/>).</param>
public sealed record CookOrderDetail(
    long Id,
    long MenuId,
    long CustomerId,
    string CustomerName,
    string? CustomerPhone,
    long? AddressId,
    string? AddressName,
    CookOrderAddress Address,
    OrderStatus Status,
    List<OrderItemResponse> Items,
    long Subtotal,
    long DeliveryFee,
    long Discount,
    long Total,
    OrderPaymentMethod PaymentMethod,
    PaidStatus PaidStatus,
    string? Comment,
    DateTimeOffset CreatedAt,
    long Paid,
    ReceiptStatus? Receipt = null,
    long ReceiptPaid = 0,
    OrderFulfillment Fulfillment = OrderFulfillment.Delivery,
    decimal? DeliveryKm = null,
    bool CustomerPaysDriver = false,
    DateTimeOffset? ReadyAt = null,
    bool CanChange = false,
    string? Version = null,
    OrderSource? Source = null);

/// <summary>A card receipt as the cook reviews it (step 16).</summary>
/// <param name="CardChanged">The cook's card changed since the receipt was sent (it shows the card it was sent to).</param>
/// <param name="AmountChanged">A waiting receipt whose order total changed since it was sent: a confirm takes the current total.</param>
/// <param name="RejectedBySystem">Rejected by the system (the order was cancelled or moved off card), not by the cook.</param>
public sealed record CookReceiptResponse(
    long Id,
    ReceiptStatus Status,
    long AmountAtUpload,
    long? ConfirmedAmount,
    string? CardLast4,
    string? CardHolder,
    bool CardChanged,
    bool AmountChanged,
    string? RejectReason,
    DateTimeOffset CreatedAt,
    DateTimeOffset? DecidedAt,
    bool RejectedBySystem = false);

/// <param name="Receipts">Newest first: the live one (if any) and the rejected attempts.</param>
/// <param name="AttemptsLeft">Receipts the customer may still send for the order.</param>
/// <param name="Card">The cook's card now; null: none set.</param>
public sealed record CookReceiptsResponse(CookOrderDetail Order, List<CookReceiptResponse> Receipts, int AttemptsLeft, Customers.PaymentCardResponse? Card);

/// <param name="Refunded">
/// Goes back to the customer with this cancel or edit: what was paid over the new total, by a receipt confirmed before the
/// close too; 0 otherwise.
/// </param>
public sealed record PlacedOrderResponse(CookOrderDetail Order, long Refunded = 0);

/// <param name="Method">How the money came: <c>cash</c> or <c>card</c> (transfer).</param>
public sealed record MarkPaidRequest(PaymentMethod Method);

/// <param name="PaidOrderIds">Orders this call marked paid; empty when they were paid already.</param>
public sealed record MarkedPaidResponse(List<long> PaidOrderIds);

public sealed record DishTotal(long MenuItemId, string Name, int Qty);

/// <param name="AddressId">0 on the pickup group.</param>
/// <param name="Name">A shared address's name; a personal one as "Aziza (Uy)", or only "Aziza" when <paramref name="Hidden"/>.</param>
/// <param name="Hidden">A personal address an admin acting as the cook may not see (step 14 plan decision 4).</param>
/// <param name="Pickup">The pickup orders (19-qadam), last.</param>
public sealed record AddressTotal(long AddressId, string Name, int Orders, long Total, bool Hidden, bool Pickup = false);

/// <param name="Orders">Every order of the menu, cancelled ones included (shown struck through).</param>
/// <param name="Dishes">Portions per dish over live (not cancelled) orders: the kitchen count.</param>
/// <param name="Addresses">Live orders and their total per address.</param>
/// <param name="CanAddOrder">The cook may add a phone order now (<see cref="OrderChangeRules.CookCanAdd"/>): the panel shows the button.</param>
public sealed record MenuOrdersResponse(List<CookOrderDetail> Orders, List<DishTotal> Dishes, List<AddressTotal> Addresses, bool CanAddOrder = false);

/// <summary>
/// Live orders of a menu (SPEC "Oshpaz paneli" 5) and phone orders the cook adds, changes or cancels on a customer's
/// behalf. Every change goes through <see cref="OrderPlacement"/>, <see cref="OrderChanges"/>,
/// <see cref="OrderCancellation"/> or <see cref="OrderHandOver"/>, under the same rules as the customer's own orders
/// (deadline, portion limits, one live order per customer and menu, idempotent client_request_id).
/// Step 7: a menu past its deadline that the job has not closed yet is closed first (<see cref="DueMenus"/>).
/// After the close the cook may still add a late phone order (charged at once, the cook gets a
/// "Qo'shimcha buyurtma" note) or cancel an order (its charge is reversed, the customer is told), for as long as
/// <see cref="OrderChangeRules"/> allows (then 409 <c>menu_finished</c>), and marks orders paid at any time ("To'landi",
/// one order or every unpaid cash order of an address).
/// </summary>
public static class CookOrderEndpoints
{
    public static IEndpointRouteBuilder MapCookOrderEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var menus = endpoints.MapGroup("/api/cook/menus").RequireCookTenant();
        menus.MapGet("{id:long}/orders", ListAsync);
        menus.MapPost("{id:long}/orders", PlaceAsync).RequireRateLimiting(RateLimits.Orders);

        var orders = endpoints.MapGroup("/api/cook/orders").RequireCookTenant();
        orders.MapPut("{id:long}", ChangeAsync).RequireRateLimiting(RateLimits.Orders);
        orders.MapPost("{id:long}/cancel", CancelAsync).RequireRateLimiting(RateLimits.Orders);
        orders.MapPost("{id:long}/payment", MarkPaidAsync).RequireRateLimiting(RateLimits.Orders);
        orders.MapPost("{id:long}/ready", ReadyAsync).RequireRateLimiting(RateLimits.Orders);
        orders.MapPost("{id:long}/complete", CompleteAsync).RequireRateLimiting(RateLimits.Orders);
        menus.MapPost("{id:long}/addresses/{addressId:long}/cash-paid", MarkAddressCashPaidAsync).RequireRateLimiting(RateLimits.Orders);
        return endpoints;
    }

    private static async Task<Results<Ok<MenuOrdersResponse>, NotFound>> ListAsync(
        long id, PreppaDbContext db, CookViewer viewer, TimeProvider time, CancellationToken cancellationToken)
    {
        var menu = await db.DailyMenus.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (menu is null)
        {
            return TypedResults.NotFound();
        }

        var ids = await db.Orders.Where(order => order.MenuId == id).OrderBy(order => order.CreatedAt).ThenBy(order => order.Id)
            .Select(order => order.Id).ToListAsync(cancellationToken);
        var details = await LoadAsync(db, ids, viewer, time, cancellationToken);
        var live = details.Where(order => order.Status != OrderStatus.Cancelled).ToList();

        var dishes = live.SelectMany(order => order.Items)
            .GroupBy(item => (item.MenuItemId, item.Name))
            .Select(group => new DishTotal(group.Key.MenuItemId, group.Key.Name, group.Sum(item => item.Qty)))
            .OrderByDescending(total => total.Qty).ToList();
        // Shared addresses by name, then personal ones under the customer ("Aziza (Uy)"), as in the summary; a hidden
        // personal address (an admin acting as the cook) only under the customer ("Aziza").
        var addresses = live.Where(order => order.AddressId is not null).GroupBy(order => order.AddressId!.Value)
            .Select(group =>
            {
                var first = group.First();
                var shared = first.Address.Kind == AddressKind.Shared;
                var name = first.Address.Hidden ? first.CustomerName
                    : shared ? first.AddressName! : $"{first.CustomerName} ({first.AddressName})";
                return (shared, total: new AddressTotal(group.Key, name, group.Count(), group.Sum(order => order.Total), first.Address.Hidden));
            })
            .OrderBy(row => row.shared ? 0 : 1).ThenBy(row => row.total.Name, StringComparer.Ordinal)
            .Select(row => row.total).ToList();
        var pickups = live.Where(order => order.Fulfillment == OrderFulfillment.Pickup).ToList();
        if (pickups.Count > 0)
        {
            addresses.Add(new AddressTotal(0, pickups[0].AddressName ?? "", pickups.Count, pickups.Sum(order => order.Total), Hidden: false, Pickup: true));
        }

        return TypedResults.Ok(new MenuOrdersResponse(details, dishes, addresses, OrderChangeRules.CookCanAdd(menu, time.GetUtcNow())));
    }

    private static async Task<Results<Created<PlacedOrderResponse>, Ok<PlacedOrderResponse>, NotFound, ProblemHttpResult>> PlaceAsync(
        long id, CookPlaceOrderRequest request, ClaimsPrincipal user, PreppaDbContext db, OrderPlacement orders,
        CookNotifications notifications, DueMenus dueMenus, AfterCommit afterCommit, CookViewer viewer, TimeProvider time,
        CancellationToken cancellationToken)
    {
        // Past the deadline but not closed yet: close it now, so this becomes a late order.
        await dueMenus.CloseIfDueAsync(id, cancellationToken);

        var pickup = request.Fulfillment == OrderFulfillment.Pickup;
        var addressId = pickup ? null : request.AddressId ?? await db.CookCustomers.Where(customer => customer.Id == request.CookCustomerId)
            .Select(customer => customer.DefaultAddressId).FirstOrDefaultAsync(cancellationToken);

        var result = await orders.PlaceAsync(
            new PlaceOrderRequest(
                request.ClientRequestId, id, request.CookCustomerId, addressId, Lines(request.Items), request.PaymentMethod,
                request.Comment, CreatedBy: user.GetUserId())
            {
                AllowClosedMenu = true,
                Pickup = pickup,
                ManualDeliveryFee = request.DeliveryFee,
            },
            cancellationToken,
            beforeCommit: async (order, placed, ct) =>
            {
                if (placed.AfterClose)
                {
                    await notifications.LateOrderAsync(order, ct);
                }
            });
        if (result.Error is not null)
        {
            return Problem(result);
        }

        afterCommit.Run();
        var body = new PlacedOrderResponse((await LoadAsync(db, [result.Order!.Id], viewer, time, cancellationToken)).Single());
        return result.Created
            ? TypedResults.Created($"/api/cook/orders/{result.Order.Id}", body)
            : TypedResults.Ok(body);
    }

    /// <summary>
    /// Changes an order; step 10: also on a closed menu (ledger adjustment of the difference, the delivery fee kept, the
    /// address locked). The customer hears old → new from the cook's bot after the close, and before it when the order was
    /// paid by a confirmed receipt: with what comes back to them, if the new total is lower.
    /// </summary>
    private static async Task<Results<Ok<PlacedOrderResponse>, NotFound, ProblemHttpResult>> ChangeAsync(
        long id, CookChangeOrderRequest request, ClaimsPrincipal user, PreppaDbContext db, OrderChanges orders, BotTexts texts,
        BotOutbox outbox, DueMenus dueMenus, AfterCommit afterCommit, CookViewer viewer, TimeProvider time, CancellationToken cancellationToken)
    {
        if (await db.Orders.Where(order => order.Id == id).Select(order => (long?)order.MenuId).FirstOrDefaultAsync(cancellationToken) is long menuId)
        {
            // Past the deadline but not closed yet: close it now, so this becomes an edit after the close.
            await dueMenus.CloseIfDueAsync(menuId, cancellationToken);
        }

        var result = await orders.ChangeAsync(
            id,
            new ChangeOrderRequest(
                request.Fulfillment == OrderFulfillment.Pickup ? null : request.AddressId, Lines(request.Items), request.PaymentMethod, request.Comment)
            {
                Pickup = request.Fulfillment == OrderFulfillment.Pickup,
                ManualDeliveryFee = request.DeliveryFee,
                ExpectedVersion = request.ExpectedVersion,
            },
            cancellationToken,
            beforeCommit: async (order, changed, ct) =>
            {
                if (changed.PreviousTotal is { } previousTotal && previousTotal != order.Total)
                {
                    await TellCustomerEditedAsync(db, texts, outbox, order, previousTotal, changed.Refunded, ct);
                }
            },
            allowClosedMenu: true,
            actorUserId: user.GetUserId());
        if (result.Error is not null)
        {
            return Problem(result);
        }

        afterCommit.Run();
        return TypedResults.Ok(new PlacedOrderResponse((await LoadAsync(db, [id], viewer, time, cancellationToken)).Single(), result.Refunded));
    }

    private static async Task<Results<Ok<PlacedOrderResponse>, NotFound, ProblemHttpResult>> CancelAsync(
        long id, ClaimsPrincipal user, HttpContext http, PreppaDbContext db, OrderCancellation orders, BotTexts texts, BotOutbox outbox,
        DueMenus dueMenus, AfterCommit afterCommit, CookViewer viewer, TimeProvider time, CancellationToken cancellationToken)
    {
        if (await db.Orders.Where(order => order.Id == id).Select(order => (long?)order.MenuId).FirstOrDefaultAsync(cancellationToken) is long menuId)
        {
            // Past the deadline but not closed yet: close it now, so this becomes a cancel after the close.
            await dueMenus.CloseIfDueAsync(menuId, cancellationToken);
        }

        var result = await orders.CancelAsync(
            id,
            cancellationToken,
            allowClosedMenu: true,
            actorUserId: user.GetUserId(),
            beforeCommit: async (order, cancelled, ct) =>
            {
                if (cancelled.AfterClose || cancelled.Refunded > 0) // step 16: a confirmed receipt refunded before the close
                {
                    await TellCustomerCancelledAsync(db, texts, outbox, order, cancelled.Refunded, ct);
                }
            },
            auditActor: http.GetAuditActor());
        if (result.Error is not null)
        {
            return Problem(result);
        }

        afterCommit.Run();
        return TypedResults.Ok(new PlacedOrderResponse((await LoadAsync(db, [id], viewer, time, cancellationToken)).Single(), result.Refunded));
    }

    /// <summary>"To'landi" for one order: cash or card transfer.</summary>
    private static async Task<Results<Ok<CookOrderDetail>, NotFound, ProblemHttpResult>> MarkPaidAsync(
        long id, MarkPaidRequest request, HttpContext http, PreppaDbContext db, OrderPayments payments, CookViewer viewer, TimeProvider time,
        CancellationToken cancellationToken)
    {
        var result = await payments.MarkOrderPaidAsync(id, request.Method, http.GetAuditActor(), cancellationToken);
        if (result.Error is { } error)
        {
            return PaymentProblem(error);
        }

        return TypedResults.Ok((await LoadAsync(db, [id], viewer, time, cancellationToken)).Single());
    }

    /// <summary>
    /// "Tayyor" (19-qadam): a pickup order is ready; the customer hears it once from the cook's bot (a repeat sends
    /// nothing). 409 <c>order_not_pickup</c> / <c>order_not_preparing</c> (before the close).
    /// </summary>
    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> ReadyAsync(
        long id, PreppaDbContext db, OrderHandOver orders, BotTexts texts, BotOutbox outbox, AfterCommit afterCommit, CancellationToken cancellationToken)
    {
        var result = await orders.MarkReadyAsync(id, cancellationToken, (order, _, ct) => TellCustomerReadyAsync(db, texts, outbox, order, ct));
        if (result.Error is not null)
        {
            return Problem(result);
        }

        afterCommit.Run();
        return TypedResults.NoContent();
    }

    /// <summary>"Berildi": a pickup or taxi order is handed over. A delivery is marked by the courier's list (409 <c>order_needs_courier</c>).</summary>
    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> CompleteAsync(
        long id, OrderHandOver orders, CancellationToken cancellationToken)
    {
        var result = await orders.CompleteAsync(id, cancellationToken);
        return result.Error is not null ? Problem(result) : TypedResults.NoContent();
    }

    /// <summary>"Buyurtmangiz tayyor! Olib ketish manzili: …" from the cook's bot, if it may message the customer. In the transaction.</summary>
    private static async Task TellCustomerReadyAsync(
        PreppaDbContext db, BotTexts texts, BotOutbox outbox, Order order, CancellationToken cancellationToken)
    {
        var customer = await db.CookCustomers.AsNoTracking()
            .Where(profile => profile.Id == order.CookCustomerId && profile.CanMessage
                && profile.User.TelegramUserId != null && profile.User.DeletedAt == null)
            .Select(profile => new { TelegramUserId = profile.User.TelegramUserId!.Value, profile.User.Language })
            .FirstOrDefaultAsync(cancellationToken);
        var bot = await db.CookBots.AsNoTracking().Where(row => row.Status == CookBotStatus.Active)
            .Select(row => (long?)row.BotId).FirstOrDefaultAsync(cancellationToken);
        if (customer is null || bot is not long botId)
        {
            return;
        }

        var cook = await db.Cooks.AsNoTracking().Select(row => row.DisplayName).SingleAsync(cancellationToken);
        var place = AddressSnapshot.Parse(order.AddressSnapshot);
        var address = place.Landmark is { Length: > 0 } landmark ? $"{place.Name} ({landmark})" : place.Name;
        outbox.Send(botId, customer.TelegramUserId, await texts.GetAsync(
            "bot.order_ready_pickup",
            customer.Language,
            order.CookId,
            cancellationToken,
            ("cook", cook),
            ("address", address),
            ("note", place.Note is { Length: > 0 } note ? " " + note : "")));
    }

    /// <summary>"Hammasi to'landi" for an address: every unpaid cash order (the courier brought the cash).</summary>
    private static async Task<Results<Ok<MarkedPaidResponse>, NotFound, ProblemHttpResult>> MarkAddressCashPaidAsync(
        long id, long addressId, HttpContext http, OrderPayments payments, CancellationToken cancellationToken)
    {
        var result = await payments.MarkAddressCashPaidAsync(id, addressId, http.GetAuditActor(), cancellationToken);
        if (result.Error is { } error)
        {
            return PaymentProblem(error);
        }

        return TypedResults.Ok(new MarkedPaidResponse([.. result.PaidOrderIds]));
    }

    private static ProblemHttpResult PaymentProblem(PaymentError error) => error switch
    {
        PaymentError.NotFound => CookProblems.Problem(StatusCodes.Status404NotFound, "not_found", "Not found."),
        PaymentError.MenuNotClosed => CookProblems.Conflict("menu_not_closed", "Orders are marked paid after the deadline."),
        PaymentError.OrderCancelled => CookProblems.Conflict("order_cancelled", "The order is cancelled."),
        PaymentError.InvalidMethod => CookProblems.BadRequest("invalid_method", "Cash or card."),
        PaymentError.PendingCourierPayments => CookProblems.Conflict("pending_courier_payments", "Confirm or reject the courier's cash first."),
        _ => throw new ArgumentOutOfRangeException(nameof(error), error, null),
    };

    /// <summary>
    /// The cook changed an order after the close (step 10, decision 9), or one paid by a confirmed receipt before it: the
    /// customer hears old → new from the cook's bot, if it may message them. Runs in the change transaction.
    /// </summary>
    private static async Task TellCustomerEditedAsync(
        PreppaDbContext db, BotTexts texts, BotOutbox outbox, Order order, long previousTotal, long refunded, CancellationToken cancellationToken)
    {
        var customer = await db.CookCustomers.AsNoTracking()
            .Where(profile => profile.Id == order.CookCustomerId && profile.CanMessage
                && profile.User.TelegramUserId != null && profile.User.DeletedAt == null)
            .Select(profile => new { TelegramUserId = profile.User.TelegramUserId!.Value, profile.User.Language })
            .FirstOrDefaultAsync(cancellationToken);
        var bot = await db.CookBots.AsNoTracking().Where(row => row.Status == CookBotStatus.Active)
            .Select(row => (long?)row.BotId).FirstOrDefaultAsync(cancellationToken);
        if (customer is null || bot is not long botId)
        {
            return;
        }

        var cook = await db.Cooks.AsNoTracking().Select(row => row.DisplayName).SingleAsync(cancellationToken);
        var date = await db.DailyMenus.Where(menu => menu.Id == order.MenuId).Select(menu => menu.Date).SingleAsync(cancellationToken);
        var items = (await ItemsAsync(db, [order.Id], cancellationToken))[order.Id];
        outbox.Send(botId, customer.TelegramUserId, await texts.GetAsync(
            "bot.order_edited_after_close",
            customer.Language,
            order.CookId,
            cancellationToken,
            ("cook", cook),
            ("date", CookNotifications.Date(date)),
            ("items", string.Join(", ", items.Select(item => $"{item.Name} × {item.Qty}"))),
            ("old", DeadlineSummary.Format(previousTotal, customer.Language)),
            ("new", DeadlineSummary.Format(order.Total, customer.Language))) + await RefundLineAsync(texts, customer.Language, order.CookId, refunded, cancellationToken));
    }

    /// <summary>
    /// The cook cancelled an order after the close: the customer hears it from the cook's bot, if it may message them.
    /// Runs in the cancel transaction.
    /// </summary>
    private static async Task TellCustomerCancelledAsync(
        PreppaDbContext db, BotTexts texts, BotOutbox outbox, Order order, long refunded, CancellationToken cancellationToken)
    {
        var customer = await db.CookCustomers.AsNoTracking()
            .Where(profile => profile.Id == order.CookCustomerId && profile.CanMessage
                && profile.User.TelegramUserId != null && profile.User.DeletedAt == null)
            .Select(profile => new { TelegramUserId = profile.User.TelegramUserId!.Value, profile.User.Language })
            .FirstOrDefaultAsync(cancellationToken);
        var bot = await db.CookBots.AsNoTracking().Where(row => row.Status == CookBotStatus.Active)
            .Select(row => (long?)row.BotId).FirstOrDefaultAsync(cancellationToken);
        if (customer is null || bot is not long botId)
        {
            return;
        }

        var cook = await db.Cooks.AsNoTracking().Select(row => row.DisplayName).SingleAsync(cancellationToken);
        var date = await db.DailyMenus.Where(menu => menu.Id == order.MenuId).Select(menu => menu.Date).SingleAsync(cancellationToken);
        var items = (await ItemsAsync(db, [order.Id], cancellationToken))[order.Id];
        outbox.Send(botId, customer.TelegramUserId, await texts.GetAsync(
            "bot.order_cancelled_by_cook",
            customer.Language,
            order.CookId,
            cancellationToken,
            ("cook", cook),
            ("date", CookNotifications.Date(date)),
            ("items", string.Join(", ", items.Select(item => $"{item.Name} × {item.Qty}")))) + await RefundLineAsync(texts, customer.Language, order.CookId, refunded, cancellationToken));
    }

    /// <summary>"X so'm sizga qaytariladi." after a cancel or edit that gave money back (no customer credit, step 10).</summary>
    private static async Task<string> RefundLineAsync(BotTexts texts, Language language, long cookId, long refunded, CancellationToken cancellationToken) =>
        refunded > 0
            ? await texts.GetAsync("bot.order_refunded", language, cookId, cancellationToken, ("amount", DeadlineSummary.Format(refunded, language)))
            : string.Empty;

    internal static List<OrderLine> Lines(List<OrderLineRequest>? items) =>
        (items ?? []).Select(item => new OrderLine(item.MenuItemId, item.Qty)).ToList();

    /// <summary>Not found stays a bare 404 (like any other tenant miss); every other refusal carries a code.</summary>
    internal static ProblemHttpResult Problem(OrderResult result) => result.Error switch
    {
        OrderError.MenuNotFound or OrderError.OrderNotFound => CookProblems.Problem(StatusCodes.Status404NotFound, "not_found", "Not found."),
        OrderError.InvalidRequest => CookProblems.BadRequest("invalid_request", "Check the lines (1–99 each) and the comment."),
        OrderError.CustomerNotFound => CookProblems.BadRequest("unknown_customer", "Unknown customer."),
        OrderError.CustomerForgotten => CookProblems.Conflict("customer_forgotten", "The customer's data was erased: their orders are only history."),
        OrderError.AddressNotFound => CookProblems.BadRequest("unknown_address", "Choose one of your active addresses."),
        OrderError.ItemNotOnMenu => CookProblems.BadRequest("item_not_on_menu", "A dish is not on this menu."),
        OrderError.MenuNotOpen => CookProblems.Conflict("menu_not_open", "The menu is not taking orders."),
        OrderError.DeadlinePassed => CookProblems.Conflict("deadline_passed", "The order deadline has passed."),
        OrderError.MenuFinished => CookProblems.Conflict("menu_finished", "The menu ended too long ago to add or change its orders."),
        OrderError.SoldOut => CookProblems.Conflict(
            "sold_out", "Not enough portions left.", ("menuItemIds", result.SoldOutMenuItemIds), ("soldOutLines", result.SoldOutLines)),
        OrderError.AlreadyOrdered => CookProblems.Conflict(
            "already_ordered", "The customer already has an order for this menu.", ("existingOrderId", result.ExistingOrderId)),
        OrderError.RequestIdInUse => CookProblems.Conflict("request_id_in_use", "This request id belongs to another order."),
        OrderError.OrderNotEditable => CookProblems.Conflict("order_not_editable", "The order can no longer be changed."),
        OrderError.OrderChanged => CookProblems.Conflict("order_changed", "The order changed since it was opened: load it again."),
        OrderError.CostChanged => CookProblems.Conflict("cost_changed", "The order costs something else by now: show it and ask again.", ("cost", result.Cost)),
        OrderError.OrderAddressLocked => CookProblems.Conflict("order_address_locked", "After the close the address cannot change."),
        OrderError.ReceiptConfirmed => CookProblems.Conflict("receipt_confirmed", "The cook confirmed the card receipt: ask the cook to change the order."),
        OrderError.OutsideRadius => CookProblems.Conflict("outside_radius", "The address is farther than the cook delivers."),
        OrderError.PickupUnavailable => CookProblems.Conflict("pickup_unavailable", "The cook does not offer pickup."),
        OrderError.AddressRequired => CookProblems.Conflict("address_required", "Choose a delivery address."),
        OrderError.OrderFulfillmentLocked => CookProblems.Conflict("order_fulfillment_locked", "After the close delivery and pickup cannot be swapped."),
        OrderError.DeliveryPointRequired => CookProblems.Conflict("delivery_point_required", "The address has no map point: type the delivery fee."),
        OrderError.OrderNotPickup => CookProblems.Conflict("order_not_pickup", "Only a pickup order is marked ready."),
        OrderError.OrderNotPreparing => CookProblems.Conflict("order_not_preparing", "The order is not being prepared yet: wait for the close."),
        OrderError.OrderNeedsCourier => CookProblems.Conflict("order_needs_courier", "A delivery is marked delivered from the courier's list."),
        _ => throw new ArgumentOutOfRangeException(nameof(result), result.Error, null),
    };

    /// <summary>
    /// Orders as the cook panel shows them, to <paramref name="viewer"/>: an admin acting as the cook gets no personal
    /// address (<see cref="CookAddressView"/>) and, as support, masked phones.
    /// </summary>
    internal static async Task<List<CookOrderDetail>> LoadAsync(
        PreppaDbContext db, List<long> ids, CookViewer viewer, TimeProvider time, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var orders = await db.Orders.AsNoTracking().Where(order => ids.Contains(order.Id))
            .Join(db.CookCustomers, order => order.CookCustomerId, customer => customer.Id, (order, customer) => new { order, customer.User.FirstName, customer.User.Phone, IsForgotten = customer.User.DeletedAt != null })
            .Join(db.DailyMenus, row => row.order.MenuId, menu => menu.Id, (row, menu) => new { row.order, row.FirstName, row.Phone, row.IsForgotten, menu })
            .ToListAsync(cancellationToken);
        var itemsByOrder = await ItemsAsync(db, ids, cancellationToken);
        var paid = await OrderLedger.PaidByOrderAsync(db.LedgerEntries, ids, cancellationToken);
        var receipts = await db.PaymentReceipts.AsNoTracking().Where(receipt => ids.Contains(receipt.OrderId))
            .GroupBy(receipt => receipt.OrderId)
            .Select(group => group.OrderByDescending(receipt => receipt.Id)
                .Select(receipt => new { receipt.OrderId, receipt.Status, receipt.PaymentId, receipt.ConfirmedAmount }).First())
            .ToDictionaryAsync(row => row.OrderId, cancellationToken);

        return orders
            .OrderBy(row => ids.IndexOf(row.order.Id))
            .Select(row =>
            {
                // What is shown comes from the order's copy: an address edited later does not change it.
                var address = CookAddressView.Of(AddressSnapshot.Parse(row.order.AddressSnapshot), viewer);
                return new CookOrderDetail(
                    row.order.Id, row.order.MenuId, row.order.CookCustomerId, row.FirstName, viewer.Phone(row.Phone), row.order.AddressId,
                    address.Name,
                    address,
                    row.order.Status,
                    [.. itemsByOrder[row.order.Id]],
                    row.order.Subtotal, row.order.DeliveryFee, row.order.Discount, row.order.Total, row.order.PaymentMethod,
                    row.order.PaidStatus, row.order.Comment, row.order.CreatedAt, paid.GetValueOrDefault(row.order.Id),
                    receipts.TryGetValue(row.order.Id, out var receipt) ? receipt.Status : null,
                    // As OrderCancellation refunds it before the close: confirmed, never written as a payment.
                    receipt is { Status: ReceiptStatus.Confirmed, PaymentId: null, ConfirmedAmount: > 0 } && paid.GetValueOrDefault(row.order.Id) == 0
                        && row.order.Status != OrderStatus.Cancelled
                        ? receipt.ConfirmedAmount.Value
                        : 0,
                    row.order.Fulfillment,
                    row.order.DeliveryKm,
                    row.order.CustomerPaysDriver,
                    row.order.ReadyAt,
                    !row.IsForgotten && OrderChangeRules.CookCanChange(row.order.Status, row.menu, now),
                    OrderVersion.Of(row.order, itemsByOrder[row.order.Id].Select(item => (item.MenuItemId, item.Qty))),
                    row.order.Source);
            })
            .ToList();
    }

    /// <summary>The orders' lines by order, each order's in menu item order.</summary>
    private static async Task<ILookup<long, OrderItemResponse>> ItemsAsync(PreppaDbContext db, List<long> ids, CancellationToken cancellationToken)
    {
        var items = await OrderLineRows.LoadAsync(db, ids, cancellationToken);
        return items.ToLookup(
            row => row.Item.OrderId,
            row => new OrderItemResponse(
                row.Item.MenuItemId, row.Name, row.Item.Qty, row.Item.UnitPrice, row.Item.LineTotal, row.Kind, row.SetId, row.Components, row.Bonuses));
    }
}
