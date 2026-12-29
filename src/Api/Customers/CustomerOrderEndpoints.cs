using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Addresses;
using Preppa.Api.Auth;
using Preppa.Api.Cooks;
using Preppa.Api.Deadlines;
using Preppa.Api.Store;
using Preppa.Api.Telegram;
using Preppa.Api.Telegram.Outbox;
using Preppa.Api.Telegram.Platform;
using Preppa.Domain.Cooks;
using Preppa.Domain.Finance;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;
using Preppa.Infrastructure.Orders;
using Preppa.Infrastructure.Persistence;
using Telegram.Bot.Types.ReplyMarkups;

namespace Preppa.Api.Customers;

/// <summary>
/// The customer's own orders (SPEC "Mijoz Mini App'i" 3–5): place, change and cancel until the deadline, history and
/// "Qarzim". Every change goes through <see cref="OrderPlacement"/>, <see cref="OrderChanges"/> or
/// <see cref="OrderCancellation"/> (server deadline, one atomic portion UPDATE per line, idempotent
/// <c>client_request_id</c>, one live order per menu). The profile always comes from the session,
/// never from the request; another customer's order is not found (404).
/// </summary>
public static class CustomerOrderEndpoints
{
    public const int DefaultPageSize = 20;

    public const int MaxPageSize = 50;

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
        PreppaDbContext db,
        OrderPlacement orders,
        BotTexts texts,
        BotOutbox outbox,
        MiniAppLinks links,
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

        // 19-qadam: pickup needs no address at all (a customer who never saved one may order).
        var pickup = request.Fulfillment == OrderFulfillment.Pickup;
        var addressId = pickup ? null : request.AddressId ?? profile.DefaultAddressId;
        if (!pickup && addressId is null)
        {
            return AddressRequired();
        }

        var result = await orders.PlaceAsync(
            new PlaceOrderRequest(
                request.ClientRequestId, id, profile.Id, addressId, CookOrderEndpoints.Lines(request.Items), request.PaymentMethod,
                request.Comment, CreatedBy: user.GetUserId())
            {
                AllowedSharedAddressIds = await CustomerAddressView.GroupSharedIdsAsync(db, groupRefs, request.Group, cancellationToken),
                Pickup = pickup,
                Expected = request.Expected,
                Source = await StoreCarts.SourceAsync(db, request.WebCart, id, cancellationToken),
            },
            cancellationToken,
            beforeCommit: async (order, placed, ct) =>
            {
                await ConfirmToCustomerAsync(db, texts, outbox, links, user, profile, order, ct);
                await notifications.NewOrderAsync(order, ct);
            });
        if (result.Error is not null)
        {
            return Problem(result);
        }

        afterCommit.Run();
        var body = new CustomerPlacedOrderResponse(
            (await LoadAsync(db, [result.Order!.Id], time, cancellationToken)).Single());
        return result.Created
            ? TypedResults.Created($"/api/customer/orders/{result.Order.Id}", body)
            : TypedResults.Ok(body);
    }

    private static async Task<Ok<CustomerOrdersPage>> ListAsync(
        long? before, int? limit, ClaimsPrincipal user, PreppaDbContext db, TimeProvider time, CancellationToken cancellationToken)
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
        long id, ClaimsPrincipal user, PreppaDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        var profile = await CustomerSession.ProfileAsync(db, user, cancellationToken);
        var owned = profile is not null
            && await db.Orders.AnyAsync(order => order.Id == id && order.CookCustomerId == profile.Id, cancellationToken);
        return owned ? TypedResults.Ok((await LoadAsync(db, [id], time, cancellationToken)).Single()) : TypedResults.NotFound();
    }

    private static async Task<Results<Ok<CustomerPlacedOrderResponse>, NotFound, ProblemHttpResult>> ChangeAsync(
        long id, CustomerChangeOrderRequest request, ClaimsPrincipal user, PreppaDbContext db, OrderChanges orders,
        AfterCommit afterCommit, GroupRefs groupRefs, TimeProvider time, CancellationToken cancellationToken)
    {
        var profile = await CustomerSession.ProfileAsync(db, user, cancellationToken);
        var current = profile is null
            ? null
            : await db.Orders.Where(order => order.Id == id && order.CookCustomerId == profile.Id)
                .Select(order => new { order.AddressId, order.Fulfillment })
                .FirstOrDefaultAsync(cancellationToken);
        if (current is null)
        {
            return TypedResults.NotFound();
        }

        // No address in the request: the order keeps its own (and its copy); from pickup back to delivery, the profile's
        // default. No fulfillment: unchanged.
        var pickup = request.Fulfillment is { } fulfillment ? fulfillment == OrderFulfillment.Pickup : current.Fulfillment == OrderFulfillment.Pickup;
        var addressId = pickup ? null : request.AddressId ?? current.AddressId ?? profile!.DefaultAddressId;
        var result = await orders.ChangeAsync(
            id,
            new ChangeOrderRequest(addressId, CookOrderEndpoints.Lines(request.Items), request.PaymentMethod, request.Comment)
            {
                AllowedSharedAddressIds = await CustomerAddressView.GroupSharedIdsAsync(db, groupRefs, request.Group, cancellationToken),
                Pickup = pickup,
                ExpectedVersion = request.ExpectedVersion,
                Expected = request.Expected,
            },
            cancellationToken,
            byCustomer: true);
        if (result.Error is not null)
        {
            return Problem(result);
        }

        afterCommit.Run();
        return TypedResults.Ok(new CustomerPlacedOrderResponse(
            (await LoadAsync(db, [id], time, cancellationToken)).Single()));
    }

    private static async Task<Results<Ok<CustomerPlacedOrderResponse>, NotFound, ProblemHttpResult>> CancelAsync(
        long id, ClaimsPrincipal user, PreppaDbContext db, OrderCancellation orders, TimeProvider time, CancellationToken cancellationToken)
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

        return TypedResults.Ok(new CustomerPlacedOrderResponse((await LoadAsync(db, [id], time, cancellationToken)).Single()));
    }

    /// <summary>"To'lanmagan": the ledger's unpaid amount less the cash a courier took (<see cref="CustomerDebt.ForCustomerAsync"/>).</summary>
    private static async Task<Results<Ok<CustomerBalanceResponse>, ProblemHttpResult>> BalanceAsync(
        ClaimsPrincipal user, PreppaDbContext db, CancellationToken cancellationToken)
    {
        var profile = await CustomerSession.ProfileAsync(db, user, cancellationToken);
        if (profile is null)
        {
            return CustomerProfileEndpoints.ProfileRequired();
        }

        var debt = await CustomerDebt.ForCustomerAsync(db, profile.Id, cancellationToken);
        var details = await db.Cooks.AsNoTracking().Select(cook => cook.PaymentDetails).SingleAsync(cancellationToken);
        return TypedResults.Ok(new CustomerBalanceResponse(debt, CustomerProfileEndpoints.Card(details)));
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
        PreppaDbContext db,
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
        var lines = (await OrderLineRows.LoadAsync(db, [order.Id], cancellationToken))
            .Select(row => new { row.Item.Id, row.Item.Qty, row.Name })
            .OrderBy(row => row.Id)
            .ToList();
        var address = AddressSnapshot.Parse(order.AddressSnapshot).Name;
        if (order.Fulfillment == OrderFulfillment.Pickup)
        {
            address = await texts.GetAsync("bot.pickup_place", language, profile.CookId, cancellationToken, ("address", address));
        }

        var text = await texts.GetAsync(
            "bot.order_accepted",
            language,
            profile.CookId,
            cancellationToken,
            ("items", string.Join(", ", lines.Select(line => $"{line.Name} × {line.Qty.ToString(CultureInfo.InvariantCulture)}"))),
            ("total", DeadlineSummary.Format(order.Total, language)),
            ("address", address));
        InlineKeyboardMarkup? markup = links.IsConfigured
            ? new InlineKeyboardMarkup(InlineKeyboardButton.WithWebApp(
                await texts.GetAsync("bot.orders_button", language, profile.CookId, cancellationToken),
                new global::Telegram.Bot.Types.WebAppInfo(links.For(user.GetBotId(), page: "orders"))))
            : null;
        outbox.Send(user.GetBotId(), user.GetTelegramUserId(), text, markup);
    }

    internal static async Task<List<CustomerOrderResponse>> LoadAsync(
        PreppaDbContext db, List<long> ids, TimeProvider time, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var orders = await db.Orders.AsNoTracking().Where(order => ids.Contains(order.Id))
            .Join(db.DailyMenus, order => order.MenuId, menu => menu.Id, (order, menu) => new { order, menu.Date, menu.DeadlineAt, menu.Status })
            .ToListAsync(cancellationToken);
        var itemsByOrder = (await OrderLineRows.LoadAsync(db, ids, cancellationToken)).ToLookup(row => row.Item.OrderId);
        var paidByCustomer = await PaidByCustomerAsync(db, ids, cancellationToken);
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
                itemsByOrder[entry.row.order.Id]
                    .Select(item => new CustomerOrderItemResponse(
                        item.Item.MenuItemId, item.DishId, item.Name, item.Item.Qty, item.Item.UnitPrice, item.Item.LineTotal,
                        item.Kind, item.SetId, item.Components, item.Bonuses))
                    .ToList(),
                entry.row.order.Subtotal,
                entry.row.order.DeliveryFee,
                entry.row.order.Discount,
                entry.row.order.Total,
                entry.row.order.PaymentMethod,
                paidByCustomer.Contains(entry.row.order.Id) ? PaidStatus.Paid : entry.row.order.PaidStatus,
                entry.row.order.Comment,
                entry.row.order.CreatedAt,
                [.. receipts[entry.row.order.Id].Select(Receipts.ReceiptEndpoints.ForCustomer)],
                Math.Max(0, Domain.Finance.PaymentReceipt.AttemptsPerOrder - receipts[entry.row.order.Id].Count()),
                entry.row.order.Fulfillment,
                entry.row.order.DeliveryKm,
                entry.row.order.CustomerPaysDriver,
                entry.row.order.ReadyAt,
                OrderVersion.Of(entry.row.order, itemsByOrder[entry.row.order.Id].Select(item => (item.Item.MenuItemId, item.Item.Qty)))))
            .ToList();
    }

    /// <summary>
    /// Unpaid orders the customer has paid as far as they can tell (2026-12-08): a courier took the cash for all that is
    /// left on it (<c>payments</c> pending, not yet confirmed by the cook). The cook still sees the order unpaid and the
    /// pending cash until the confirm; a reject makes it unpaid for the customer again.
    /// </summary>
    private static async Task<HashSet<long>> PaidByCustomerAsync(PreppaDbContext db, List<long> ids, CancellationToken cancellationToken)
    {
        var pending = await db.Payments.AsNoTracking()
            .Where(payment => payment.Status == PaymentStatus.Pending && payment.OrderId != null && ids.Contains(payment.OrderId.Value))
            .Select(payment => new { OrderId = payment.OrderId!.Value, payment.Amount })
            .ToListAsync(cancellationToken);
        if (pending.Count == 0)
        {
            return [];
        }

        var orderIds = pending.Select(row => row.OrderId).ToList();
        var totals = await db.Orders.AsNoTracking().Where(order => orderIds.Contains(order.Id) && order.PaidStatus == PaidStatus.Unpaid)
            .ToDictionaryAsync(order => order.Id, order => order.Total, cancellationToken);
        var paid = await db.LedgerEntries.AsNoTracking()
            .Where(entry => entry.OrderId != null && orderIds.Contains(entry.OrderId.Value)
                && (entry.Type == LedgerEntryType.Payment || entry.Type == LedgerEntryType.Refund))
            .GroupBy(entry => entry.OrderId!.Value)
            .Select(group => new { OrderId = group.Key, Sum = group.Sum(entry => entry.Amount) })
            .ToDictionaryAsync(row => row.OrderId, row => row.Sum, cancellationToken);
        return [.. pending
            .Where(row => totals.TryGetValue(row.OrderId, out var total) && row.Amount >= total - paid.GetValueOrDefault(row.OrderId))
            .Select(row => row.OrderId)];
    }
}
