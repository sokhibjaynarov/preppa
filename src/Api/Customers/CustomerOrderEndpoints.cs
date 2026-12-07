using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Addresses;
using Oshpazim.Api.Auth;
using Oshpazim.Api.Cooks;
using Oshpazim.Api.Deadlines;
using Oshpazim.Api.Telegram;
using Oshpazim.Api.Telegram.Outbox;
using Oshpazim.Api.Telegram.Platform;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Orders;
using Oshpazim.Infrastructure.Orders;
using Oshpazim.Infrastructure.Persistence;
using Telegram.Bot.Types.ReplyMarkups;

namespace Oshpazim.Api.Customers;

/// <summary>
/// The customer's own orders (SPEC "Mijoz Mini App'i" 3–5): place, change and cancel until the deadline, history and
/// "Qarzim". Every change goes through <see cref="OrderService"/> (server deadline, one atomic portion UPDATE per
/// line, idempotent <c>client_request_id</c>, one live order per menu). The profile always comes from the session,
/// never from the request; another customer's order is not found (404).
/// </summary>
public static class CustomerOrderEndpoints
{
    public const int DefaultPageSize = 20;

    public const int MaxPageSize = 50;

    private static readonly NumberFormatInfo Money = new() { NumberGroupSeparator = " ", NumberGroupSizes = [3] };

    public static IEndpointRouteBuilder MapCustomerOrderEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var customer = endpoints.MapGroup("/api/customer").RequireCustomerTenant();
        customer.MapPost("menus/{id:long}/orders", PlaceAsync).RequireRateLimiting(RateLimits.Orders);
        customer.MapGet("orders", ListAsync);
        customer.MapGet("orders/{id:long}", GetAsync);
        customer.MapPut("orders/{id:long}", ChangeAsync).RequireRateLimiting(RateLimits.Orders);
        customer.MapPost("orders/{id:long}/cancel", CancelAsync).RequireRateLimiting(RateLimits.Orders);
        customer.MapGet("balance", BalanceAsync);
        return endpoints;
    }

    private static async Task<Results<Created<CustomerPlacedOrderResponse>, Ok<CustomerPlacedOrderResponse>, NotFound, ProblemHttpResult>> PlaceAsync(
        long id,
        CustomerPlaceOrderRequest request,
        ClaimsPrincipal user,
        OshpazimDbContext db,
        OrderService orders,
        BotTexts texts,
        BotOutbox outbox,
        MiniAppLinks links,
        CookMessenger cookMessenger,
        CookNotifications notifications,
        AfterCommit afterCommit,
        GroupRefs groupRefs,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        var profile = await CustomerSession.ProfileAsync(db, user, cancellationToken);
        if (profile is null)
        {
            return CustomerProfileEndpoints.ProfileRequired();
        }

        if ((request.AddressId ?? profile.DefaultAddressId) is not long addressId)
        {
            return AddressRequired();
        }

        var result = await orders.PlaceAsync(
            new PlaceOrderRequest(
                request.ClientRequestId, id, profile.Id, addressId, CookOrderEndpoints.Lines(request.Items), request.PaymentMethod,
                request.Comment, CreatedBy: user.GetUserId())
            {
                AllowedSharedAddressIds = await CustomerAddressView.GroupSharedIdsAsync(db, groupRefs, request.Group, cancellationToken),
            },
            cancellationToken,
            beforeCommit: async (order, placed, ct) =>
            {
                await ConfirmToCustomerAsync(db, texts, outbox, links, user, profile, order, ct);
                await AlertCreditLimitAsync(db, cookMessenger, time, profile, order, placed, ct);
                await notifications.NewOrderAsync(order, ct);
            });
        if (result.Error is not null)
        {
            return Problem(result);
        }

        afterCommit.Run();
        var body = new CustomerPlacedOrderResponse(
            (await LoadAsync(db, [result.Order!.Id], time, cancellationToken)).Single(), result.CreditLimitExceeded);
        return result.Created
            ? TypedResults.Created($"/api/customer/orders/{result.Order.Id}", body)
            : TypedResults.Ok(body);
    }

    private static async Task<Ok<CustomerOrdersPage>> ListAsync(
        long? before, int? limit, ClaimsPrincipal user, OshpazimDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        var profile = await CustomerSession.ProfileAsync(db, user, cancellationToken);
        if (profile is null)
        {
            return TypedResults.Ok(new CustomerOrdersPage([], null));
        }

        var size = Math.Clamp(limit ?? DefaultPageSize, 1, MaxPageSize);
        var ids = await db.Orders
            .Where(order => order.CookCustomerId == profile.Id && (before == null || order.Id < before))
            .OrderByDescending(order => order.Id)
            .Select(order => order.Id)
            .Take(size + 1)
            .ToListAsync(cancellationToken);
        var page = ids.Take(size).ToList();
        return TypedResults.Ok(new CustomerOrdersPage(
            await LoadAsync(db, page, time, cancellationToken), ids.Count > size ? page[^1] : null));
    }

    private static async Task<Results<Ok<CustomerOrderResponse>, NotFound>> GetAsync(
        long id, ClaimsPrincipal user, OshpazimDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        var profile = await CustomerSession.ProfileAsync(db, user, cancellationToken);
        var owned = profile is not null
            && await db.Orders.AnyAsync(order => order.Id == id && order.CookCustomerId == profile.Id, cancellationToken);
        return owned ? TypedResults.Ok((await LoadAsync(db, [id], time, cancellationToken)).Single()) : TypedResults.NotFound();
    }

    private static async Task<Results<Ok<CustomerPlacedOrderResponse>, NotFound, ProblemHttpResult>> ChangeAsync(
        long id, CustomerChangeOrderRequest request, ClaimsPrincipal user, OshpazimDbContext db, OrderService orders, CookMessenger cookMessenger,
        AfterCommit afterCommit, GroupRefs groupRefs, TimeProvider time, CancellationToken cancellationToken)
    {
        var profile = await CustomerSession.ProfileAsync(db, user, cancellationToken);
        var orderAddress = profile is null
            ? null
            : await db.Orders.Where(order => order.Id == id && order.CookCustomerId == profile.Id)
                .Select(order => (long?)order.AddressId)
                .FirstOrDefaultAsync(cancellationToken);
        if (orderAddress is not long currentAddress)
        {
            return TypedResults.NotFound();
        }

        // No address in the request: the order keeps its own (and its copy).
        var result = await orders.ChangeAsync(
            id,
            new ChangeOrderRequest(request.AddressId ?? currentAddress, CookOrderEndpoints.Lines(request.Items), request.PaymentMethod, request.Comment)
            {
                AllowedSharedAddressIds = await CustomerAddressView.GroupSharedIdsAsync(db, groupRefs, request.Group, cancellationToken),
            },
            cancellationToken,
            beforeCommit: (order, changed, ct) => AlertCreditLimitAsync(db, cookMessenger, time, profile!, order, changed, ct),
            byCustomer: true);
        if (result.Error is not null)
        {
            return Problem(result);
        }

        afterCommit.Run();
        return TypedResults.Ok(new CustomerPlacedOrderResponse(
            (await LoadAsync(db, [id], time, cancellationToken)).Single(), result.CreditLimitExceeded));
    }

    private static async Task<Results<Ok<CustomerPlacedOrderResponse>, NotFound, ProblemHttpResult>> CancelAsync(
        long id, ClaimsPrincipal user, OshpazimDbContext db, OrderService orders, TimeProvider time, CancellationToken cancellationToken)
    {
        var profile = await CustomerSession.ProfileAsync(db, user, cancellationToken);
        if (profile is null || !await db.Orders.AnyAsync(order => order.Id == id && order.CookCustomerId == profile.Id, cancellationToken))
        {
            return TypedResults.NotFound();
        }

        var result = await orders.CancelAsync(id, cancellationToken, byCustomer: true);
        if (result.Error is not null)
        {
            return Problem(result);
        }

        return TypedResults.Ok(new CustomerPlacedOrderResponse((await LoadAsync(db, [id], time, cancellationToken)).Single(), CreditLimitExceeded: false));
    }

    /// <summary>"Qarzim": the same formula as the credit limit check (<see cref="CustomerDebt"/>).</summary>
    private static async Task<Results<Ok<CustomerBalanceResponse>, ProblemHttpResult>> BalanceAsync(
        ClaimsPrincipal user, OshpazimDbContext db, CancellationToken cancellationToken)
    {
        var profile = await CustomerSession.ProfileAsync(db, user, cancellationToken);
        if (profile is null)
        {
            return CustomerProfileEndpoints.ProfileRequired();
        }

        var debt = await CustomerDebt.ComputeAsync(db, profile.Id, exceptOrderId: null, cancellationToken);
        var details = await db.Cooks.AsNoTracking().Select(cook => cook.PaymentDetails).SingleAsync(cancellationToken);
        return TypedResults.Ok(new CustomerBalanceResponse(
            debt.Total, debt.LedgerBalance, debt.OpenCreditOrders, profile.CreditLimit, CustomerProfileEndpoints.Card(details)));
    }

    /// <summary>Not found stays a bare 404; the customer's own refusals get their own codes, the rest the order service's.</summary>
    private static ProblemHttpResult Problem(OrderResult result) => result.Error switch
    {
        OrderError.CustomerNotFound => CustomerProfileEndpoints.ProfileRequired(),
        OrderError.AddressNotFound => AddressInput.NotFound(),
        _ => CookOrderEndpoints.Problem(result),
    };

    private static ProblemHttpResult AddressRequired() =>
        CookProblems.Conflict("address_required", "Choose your address first.");

    /// <summary>In the new order's transaction: the "accepted" message through the cook's bot, only if it may message the customer.</summary>
    private static async Task ConfirmToCustomerAsync(
        OshpazimDbContext db,
        BotTexts texts,
        BotOutbox outbox,
        MiniAppLinks links,
        ClaimsPrincipal user,
        CookCustomer profile,
        Order order,
        CancellationToken cancellationToken)
    {
        if (!profile.CanMessage)
        {
            return;
        }

        var language = await db.Users.AsNoTracking().Where(row => row.Id == profile.UserId).Select(row => row.Language).SingleAsync(cancellationToken);
        var lines = await db.OrderItems.AsNoTracking().Where(item => item.OrderId == order.Id)
            .Join(db.DailyMenuItems, item => item.MenuItemId, menuItem => menuItem.Id, (item, menuItem) => new { item.Qty, item.Id, menuItem.DishId })
            .Join(db.Dishes, row => row.DishId, dish => dish.Id, (row, dish) => new { row.Id, row.Qty, dish.Name })
            .OrderBy(row => row.Id)
            .ToListAsync(cancellationToken);
        var address = AddressSnapshot.Parse(order.AddressSnapshot).Name;
        var text = await texts.GetAsync(
            "bot.order_accepted",
            language,
            profile.CookId,
            cancellationToken,
            ("items", string.Join(", ", lines.Select(line => $"{line.Name} × {line.Qty.ToString(CultureInfo.InvariantCulture)}"))),
            ("total", order.Total.ToString("#,0", Money)),
            ("address", address));
        InlineKeyboardMarkup? markup = links.IsConfigured
            ? new InlineKeyboardMarkup(InlineKeyboardButton.WithWebApp(
                await texts.GetAsync("bot.orders_button", language, profile.CookId, cancellationToken),
                new global::Telegram.Bot.Types.WebAppInfo(links.For(user.GetBotId(), page: "orders"))))
            : null;
        outbox.Send(user.GetBotId(), user.GetTelegramUserId(), text, markup);
    }

    /// <summary>
    /// Placed or changed over the credit limit (the cook only warns): a note to the cook through the platform bot, once per
    /// order. Runs in the order service's transaction with the order locked, so two changes cannot both send it.
    /// </summary>
    private static async Task AlertCreditLimitAsync(
        OshpazimDbContext db,
        CookMessenger cookMessenger,
        TimeProvider time,
        CookCustomer profile,
        Order order,
        OrderResult result,
        CancellationToken cancellationToken)
    {
        if (result is not { CreditLimitExceeded: true, CreditDebt: long debt, CreditLimit: long limit } || order.CreditAlertSentAt is not null)
        {
            return;
        }

        var name = await db.Users.AsNoTracking().Where(row => row.Id == profile.UserId).Select(row => row.FirstName).SingleAsync(cancellationToken);
        await cookMessenger.NotifyAsync(
            profile.CookId,
            "cook.credit_limit_exceeded",
            null,
            cancellationToken,
            ("name", name),
            ("debt", debt.ToString("#,0", Money)),
            ("limit", limit.ToString("#,0", Money)));
        order.CreditAlertSentAt = time.GetUtcNow();
    }

    internal static async Task<List<CustomerOrderResponse>> LoadAsync(
        OshpazimDbContext db, List<long> ids, TimeProvider time, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var orders = await db.Orders.AsNoTracking().Where(order => ids.Contains(order.Id))
            .Join(db.DailyMenus, order => order.MenuId, menu => menu.Id, (order, menu) => new { order, menu.Date, menu.DeadlineAt, menu.Status })
            .ToListAsync(cancellationToken);
        var items = await db.OrderItems.AsNoTracking().Where(item => ids.Contains(item.OrderId))
            .Join(db.DailyMenuItems, item => item.MenuItemId, menuItem => menuItem.Id, (item, menuItem) => new { item, menuItem.DishId })
            .Join(db.Dishes, row => row.DishId, dish => dish.Id, (row, dish) => new { row.item, row.DishId, dish.Name })
            .ToListAsync(cancellationToken);
        var itemsByOrder = items.ToLookup(row => row.item.OrderId);
        var receipts = (await db.PaymentReceipts.AsNoTracking().Where(receipt => ids.Contains(receipt.OrderId))
                .OrderByDescending(receipt => receipt.Id)
                .ToListAsync(cancellationToken))
            .ToLookup(receipt => receipt.OrderId);

        return orders
            .OrderBy(row => ids.IndexOf(row.order.Id))
            .Select(row => (row, Address: AddressSnapshot.Parse(row.order.AddressSnapshot)))
            .Select(entry => new CustomerOrderResponse(
                entry.row.order.Id,
                entry.row.order.MenuId,
                entry.row.Date,
                entry.row.DeadlineAt,
                entry.row.order.Status,
                Editable: entry.row.order.Status == OrderStatus.Accepted && entry.row.Status == MenuStatus.Open && now < entry.row.DeadlineAt,
                entry.row.order.AddressId,
                entry.Address.Name,
                CustomerOrderAddress.From(entry.Address),
                itemsByOrder[entry.row.order.Id].OrderBy(item => item.item.MenuItemId)
                    .Select(item => new CustomerOrderItemResponse(
                        item.item.MenuItemId, item.DishId, item.Name, item.item.Qty, item.item.UnitPrice, item.item.LineTotal))
                    .ToList(),
                entry.row.order.Subtotal,
                entry.row.order.DeliveryFee,
                entry.row.order.Discount,
                entry.row.order.Total,
                entry.row.order.PaymentMethod,
                entry.row.order.PaidStatus,
                entry.row.order.Comment,
                entry.row.order.CreatedAt,
                [.. receipts[entry.row.order.Id].Select(Receipts.ReceiptEndpoints.ForCustomer)],
                Math.Max(0, Domain.Finance.PaymentReceipt.AttemptsPerOrder - receipts[entry.row.order.Id].Count())))
            .ToList();
    }
}
