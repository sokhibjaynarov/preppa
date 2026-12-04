using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Auth;
using Oshpazim.Domain.Orders;
using Oshpazim.Infrastructure.Orders;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Cooks;

public sealed record OrderLineRequest(long MenuItemId, int Qty);

/// <param name="OfficeId">Null: the customer's own office.</param>
public sealed record CookPlaceOrderRequest(
    Guid ClientRequestId, long CookCustomerId, long? OfficeId, List<OrderLineRequest>? Items,
    OrderPaymentMethod PaymentMethod, string? Comment);

public sealed record CookChangeOrderRequest(long OfficeId, List<OrderLineRequest>? Items, OrderPaymentMethod PaymentMethod, string? Comment);

public sealed record OrderItemResponse(long MenuItemId, string Name, int Qty, long UnitPrice, long LineTotal);

public sealed record CookOrderDetail(
    long Id,
    long MenuId,
    long CustomerId,
    string CustomerName,
    string? CustomerPhone,
    long OfficeId,
    string OfficeName,
    OrderStatus Status,
    List<OrderItemResponse> Items,
    long Subtotal,
    long DeliveryFee,
    long Discount,
    long Total,
    OrderPaymentMethod PaymentMethod,
    PaidStatus PaidStatus,
    string? Comment,
    DateTimeOffset CreatedAt);

/// <param name="CreditLimitExceeded">Accepted over the customer's credit limit: the cook only warns.</param>
public sealed record PlacedOrderResponse(CookOrderDetail Order, bool CreditLimitExceeded);

public sealed record DishTotal(long MenuItemId, string Name, int Qty);

public sealed record OfficeTotal(long OfficeId, string Name, int Orders, long Total);

/// <param name="Orders">Every order of the menu, cancelled ones included (shown struck through).</param>
/// <param name="Dishes">Portions per dish over live (not cancelled) orders: the kitchen count.</param>
/// <param name="Offices">Live orders and their total per office.</param>
public sealed record MenuOrdersResponse(List<CookOrderDetail> Orders, List<DishTotal> Dishes, List<OfficeTotal> Offices);

/// <summary>
/// Live orders of a menu (SPEC "Oshpaz paneli" 5) and phone orders the cook adds, changes or cancels on a customer's
/// behalf. Every change goes through <see cref="OrderService"/>, under the same rules as the customer's own orders
/// (deadline, portion limits, one live order per customer and menu, idempotent client_request_id).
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
        return endpoints;
    }

    private static async Task<Results<Ok<MenuOrdersResponse>, NotFound>> ListAsync(
        long id, OshpazimDbContext db, CancellationToken cancellationToken)
    {
        if (!await db.DailyMenus.AnyAsync(menu => menu.Id == id, cancellationToken))
        {
            return TypedResults.NotFound();
        }

        var ids = await db.Orders.Where(order => order.MenuId == id).OrderBy(order => order.CreatedAt).ThenBy(order => order.Id)
            .Select(order => order.Id).ToListAsync(cancellationToken);
        var details = await LoadAsync(db, ids, cancellationToken);
        var live = details.Where(order => order.Status != OrderStatus.Cancelled).ToList();

        var dishes = live.SelectMany(order => order.Items)
            .GroupBy(item => (item.MenuItemId, item.Name))
            .Select(group => new DishTotal(group.Key.MenuItemId, group.Key.Name, group.Sum(item => item.Qty)))
            .OrderByDescending(total => total.Qty).ToList();
        var offices = live.GroupBy(order => (order.OfficeId, order.OfficeName))
            .Select(group => new OfficeTotal(group.Key.OfficeId, group.Key.OfficeName, group.Count(), group.Sum(order => order.Total)))
            .OrderBy(total => total.Name).ToList();

        return TypedResults.Ok(new MenuOrdersResponse(details, dishes, offices));
    }

    private static async Task<Results<Created<PlacedOrderResponse>, Ok<PlacedOrderResponse>, NotFound, ProblemHttpResult>> PlaceAsync(
        long id, CookPlaceOrderRequest request, ClaimsPrincipal user, OshpazimDbContext db, OrderService orders,
        CancellationToken cancellationToken)
    {
        var officeId = request.OfficeId ?? await db.CookCustomers.Where(customer => customer.Id == request.CookCustomerId)
            .Select(customer => customer.OfficeId).FirstOrDefaultAsync(cancellationToken) ?? 0;

        var result = await orders.PlaceAsync(
            new PlaceOrderRequest(
                request.ClientRequestId, id, request.CookCustomerId, officeId, Lines(request.Items), request.PaymentMethod,
                request.Comment, CreatedBy: user.GetUserId()),
            cancellationToken);
        if (result.Error is not null)
        {
            return Problem(result);
        }

        var body = new PlacedOrderResponse((await LoadAsync(db, [result.Order!.Id], cancellationToken)).Single(), result.CreditLimitExceeded);
        return result.Created
            ? TypedResults.Created($"/api/cook/orders/{result.Order.Id}", body)
            : TypedResults.Ok(body);
    }

    private static async Task<Results<Ok<PlacedOrderResponse>, NotFound, ProblemHttpResult>> ChangeAsync(
        long id, CookChangeOrderRequest request, OshpazimDbContext db, OrderService orders, CancellationToken cancellationToken)
    {
        var result = await orders.ChangeAsync(
            id, new ChangeOrderRequest(request.OfficeId, Lines(request.Items), request.PaymentMethod, request.Comment), cancellationToken);
        if (result.Error is not null)
        {
            return Problem(result);
        }

        return TypedResults.Ok(new PlacedOrderResponse((await LoadAsync(db, [id], cancellationToken)).Single(), result.CreditLimitExceeded));
    }

    private static async Task<Results<Ok<PlacedOrderResponse>, NotFound, ProblemHttpResult>> CancelAsync(
        long id, OshpazimDbContext db, OrderService orders, CancellationToken cancellationToken)
    {
        var result = await orders.CancelAsync(id, cancellationToken);
        if (result.Error is not null)
        {
            return Problem(result);
        }

        return TypedResults.Ok(new PlacedOrderResponse((await LoadAsync(db, [id], cancellationToken)).Single(), CreditLimitExceeded: false));
    }

    internal static List<OrderLine> Lines(List<OrderLineRequest>? items) =>
        (items ?? []).Select(item => new OrderLine(item.MenuItemId, item.Qty)).ToList();

    /// <summary>Not found stays a bare 404 (like any other tenant miss); every other refusal carries a code.</summary>
    internal static ProblemHttpResult Problem(OrderResult result) => result.Error switch
    {
        OrderError.MenuNotFound or OrderError.OrderNotFound => CookProblems.Problem(StatusCodes.Status404NotFound, "not_found", "Not found."),
        OrderError.InvalidRequest => CookProblems.BadRequest("invalid_request", "Check the lines (1–99 each) and the comment."),
        OrderError.CustomerNotFound => CookProblems.BadRequest("unknown_customer", "Unknown customer."),
        OrderError.OfficeNotFound => CookProblems.BadRequest("unknown_office", "Choose one of your active offices."),
        OrderError.ItemNotOnMenu => CookProblems.BadRequest("item_not_on_menu", "A dish is not on this menu."),
        OrderError.CreditNotAllowed => CookProblems.BadRequest("credit_not_allowed", "Credit (nasiya) is turned off."),
        OrderError.MenuNotOpen => CookProblems.Conflict("menu_not_open", "The menu is not taking orders."),
        OrderError.DeadlinePassed => CookProblems.Conflict("deadline_passed", "The order deadline has passed."),
        OrderError.SoldOut => CookProblems.Conflict("sold_out", "Not enough portions left.", ("menuItemIds", result.SoldOutMenuItemIds)),
        OrderError.CreditLimitExceeded => CookProblems.Conflict("credit_limit_exceeded", "Over the customer's credit limit."),
        OrderError.AlreadyOrdered => CookProblems.Conflict(
            "already_ordered", "The customer already has an order for this menu.", ("existingOrderId", result.ExistingOrderId)),
        OrderError.RequestIdInUse => CookProblems.Conflict("request_id_in_use", "This request id belongs to another order."),
        OrderError.OrderNotEditable => CookProblems.Conflict("order_not_editable", "The order can no longer be changed."),
        _ => throw new ArgumentOutOfRangeException(nameof(result), result.Error, null),
    };

    internal static async Task<List<CookOrderDetail>> LoadAsync(OshpazimDbContext db, List<long> ids, CancellationToken cancellationToken)
    {
        var orders = await db.Orders.AsNoTracking().Where(order => ids.Contains(order.Id))
            .Join(db.CookCustomers, order => order.CookCustomerId, customer => customer.Id, (order, customer) => new { order, customer.User.FirstName, customer.User.Phone })
            .Join(db.Offices, row => row.order.OfficeId, office => office.Id, (row, office) => new { row.order, row.FirstName, row.Phone, OfficeName = office.Name })
            .ToListAsync(cancellationToken);
        var items = await db.OrderItems.AsNoTracking().Where(item => ids.Contains(item.OrderId))
            .Join(db.DailyMenuItems, item => item.MenuItemId, menuItem => menuItem.Id, (item, menuItem) => new { item, menuItem.DishId })
            .Join(db.Dishes, row => row.DishId, dish => dish.Id, (row, dish) => new { row.item, dish.Name })
            .ToListAsync(cancellationToken);
        var itemsByOrder = items.ToLookup(row => row.item.OrderId);

        return orders
            .OrderBy(row => ids.IndexOf(row.order.Id))
            .Select(row => new CookOrderDetail(
                row.order.Id, row.order.MenuId, row.order.CookCustomerId, row.FirstName, row.Phone, row.order.OfficeId, row.OfficeName,
                row.order.Status,
                itemsByOrder[row.order.Id].OrderBy(item => item.item.MenuItemId)
                    .Select(item => new OrderItemResponse(item.item.MenuItemId, item.Name, item.item.Qty, item.item.UnitPrice, item.item.LineTotal))
                    .ToList(),
                row.order.Subtotal, row.order.DeliveryFee, row.order.Discount, row.order.Total, row.order.PaymentMethod,
                row.order.PaidStatus, row.order.Comment, row.order.CreatedAt))
            .ToList();
    }
}
