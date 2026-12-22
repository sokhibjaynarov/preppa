using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Preppa.Api.Addresses;
using Preppa.Api.Auth;
using Preppa.Api.Deadlines;
using Preppa.Domain.Cooks;
using Preppa.Domain.Delivery;
using Preppa.Domain.Finance;
using Preppa.Infrastructure.Courier;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Telegram;

namespace Preppa.Api.Cooks;

/// <param name="State"><c>active</c>, <c>expired</c> or <c>revoked</c>.</param>
/// <param name="Url">
/// The page to send the courier (<c>{MiniAppUrl}c/&lt;token&gt;</c>), only while the link works; only the cook gets it,
/// never an admin acting as the cook (step 14: the token opens the personal stops and phones).
/// </param>
/// <param name="Expected">"Olinishi kerak" (<see cref="CourierLinkTotals"/>).</param>
/// <param name="Marked">"Kuryer belgilagan": pending + confirmed.</param>
/// <param name="CookMarked">Paid on the link's cash orders without the courier.</param>
public sealed record CookCourierLinkResponse(
    long Id,
    string? CourierName,
    string State,
    string? Url,
    long[] AddressIds,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? StartedAt,
    long Expected,
    long Marked,
    long Pending,
    long Confirmed,
    long Difference,
    long CookMarked,
    IReadOnlyList<CookCourierPaymentResponse> Payments);

/// <summary>Cash the link's courier entered: pending (to confirm or reject) or confirmed.</summary>
public sealed record CookCourierPaymentResponse(
    long Id, long OrderId, long AddressId, string CustomerName, long Amount, PaymentStatus Status, DateTimeOffset CreatedAt);

/// <summary>A stop a link can take, with the orders a courier brings there (no taxi, no pickup).</summary>
/// <param name="Title">A shared address's name; a personal one as "Aziza (Uy)", or only "Aziza" when <paramref name="Hidden"/>.</param>
/// <param name="LinkId">The active link this stop is on; null: on none (a warning: no courier knows it).</param>
/// <param name="Cash">What is still to be collected in cash on these orders.</param>
/// <param name="Hidden">A personal address an admin acting as the cook may not see (step 14 plan decision 4).</param>
public sealed record CookCourierAddressResponse(long Id, AddressKind Kind, string Title, int Orders, long Cash, long? LinkId, bool Hidden);

public sealed record CookCourierLinksResponse(IReadOnlyList<CookCourierAddressResponse> Addresses, IReadOnlyList<CookCourierLinkResponse> Links);

public sealed record CreateCourierLinkRequest(string? CourierName, long[]? AddressIds);

/// <param name="Amount">What the cook saw: another amount by now is 409 <c>amount_changed</c> with the current one. Null: not checked.</param>
public sealed record ConfirmCourierPaymentRequest(long? Amount = null);

/// <param name="Payments">
/// The payments the cook saw: exactly these are confirmed, all or none (409 with the <c>paymentId</c> that changed, is gone
/// or is over the debt). Null: whatever is pending on the link now, each on its own.
/// </param>
public sealed record ConfirmCourierPaymentsRequest(IReadOnlyList<CourierPaymentRequest>? Payments = null);

/// <summary>A courier's payment as the cook saw it.</summary>
public sealed record CourierPaymentRequest(long Id, long Amount);

/// <param name="Code">Null: confirmed; otherwise why not (<c>courier_payment_exceeds_debt</c> with <see cref="MaxAmount"/>).</param>
public sealed record CourierConfirmItem(long PaymentId, string? Code, long? MaxAmount);

public sealed record CourierConfirmAllResponse(IReadOnlyList<CourierConfirmItem> Results);

/// <summary>
/// The cook's "Kuryer" screen (SPEC "Kuryer" 1–2, 6–7, step 13 decisions 3, 12, 13, 16, 17): links for chosen
/// addresses of a closed menu, sharing and revoking them, the reconciliation and the courier's cash to confirm or
/// reject. Thin: the rules live in <see cref="CourierLinks"/>, <see cref="CourierPaymentConfirmations"/> and
/// <see cref="CourierReconciliation"/>.
/// </summary>
public static class CookCourierEndpoints
{
    public static IEndpointRouteBuilder MapCookCourierEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var menus = endpoints.MapGroup("/api/cook/menus").RequireCookTenant();
        menus.MapGet("{id:long}/courier-links", ListAsync);
        menus.MapPost("{id:long}/courier-links", CreateAsync);
        var links = endpoints.MapGroup("/api/cook/courier-links").RequireCookTenant();
        links.MapPost("{id:long}/revoke", RevokeAsync);
        links.MapPost("{id:long}/payments/confirm-all", ConfirmAllAsync);
        var payments = endpoints.MapGroup("/api/cook/courier-payments").RequireCookTenant();
        payments.MapPost("{id:long}/confirm", ConfirmAsync);
        payments.MapPost("{id:long}/reject", RejectAsync);
        return endpoints;
    }

    private static async Task<Results<Ok<CookCourierLinksResponse>, ProblemHttpResult>> ListAsync(
        long id,
        PreppaDbContext db,
        DeadlineSummary summary,
        IOptions<TelegramOptions> telegram,
        TimeProvider clock,
        CookViewer viewer,
        CancellationToken cancellationToken)
    {
        if (!await db.DailyMenus.AnyAsync(menu => menu.Id == id, cancellationToken))
        {
            return NotFound();
        }

        return TypedResults.Ok(await LoadAsync(db, summary, telegram.Value, clock, viewer, id, cancellationToken));
    }

    private static async Task<Results<Ok<CookCourierLinkResponse>, ProblemHttpResult>> CreateAsync(
        long id,
        CreateCourierLinkRequest request,
        ClaimsPrincipal user,
        PreppaDbContext db,
        CourierLinks links,
        DeadlineSummary summary,
        IOptions<TelegramOptions> telegram,
        TimeProvider clock,
        CookViewer viewer,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(telegram.Value.MiniAppUrl))
        {
            return CookProblems.Problem(StatusCodes.Status503ServiceUnavailable, "mini_app_not_configured", "Telegram:MiniAppUrl is not set: no link to give.");
        }

        var result = await links.CreateAsync(id, request.AddressIds ?? [], request.CourierName, user.GetUserId(), cancellationToken);
        switch (result.Error)
        {
            case CourierLinkError.NotFound:
                return NotFound();
            case CourierLinkError.MenuNotClosed:
                return CookProblems.Conflict("menu_not_closed", "A courier link is made once the menu is closed.");
            case CourierLinkError.NoAddresses:
                return CookProblems.BadRequest("no_addresses", "Choose at least one address.");
            case CourierLinkError.UnknownAddress:
                return CookProblems.BadRequest("unknown_address", "Only the menu's addresses with orders.");
            case CourierLinkError.AddressAlreadyAssigned:
                return CookProblems.Conflict("address_already_assigned", "An address is already on another courier's link.");
            case CourierLinkError.InvalidName:
                return CookProblems.BadRequest("invalid_courier_name", $"At most {CourierLinkRules.MaxNameLength} characters.");
        }

        var all = await LoadAsync(db, summary, telegram.Value, clock, viewer, id, cancellationToken);
        return TypedResults.Ok(all.Links.Single(link => link.Id == result.Link!.Id));
    }

    private static async Task<Results<Ok<CookCourierLinkResponse>, ProblemHttpResult>> RevokeAsync(
        long id,
        ClaimsPrincipal user,
        PreppaDbContext db,
        CourierLinks links,
        DeadlineSummary summary,
        IOptions<TelegramOptions> telegram,
        TimeProvider clock,
        CookViewer viewer,
        CancellationToken cancellationToken)
    {
        var result = await links.RevokeAsync(id, user.GetUserId(), cancellationToken);
        if (result.Link is null)
        {
            return NotFound();
        }

        var all = await LoadAsync(db, summary, telegram.Value, clock, viewer, result.Link.MenuId, cancellationToken);
        return TypedResults.Ok(all.Links.Single(link => link.Id == id));
    }

    private static async Task<Results<Ok<CookCourierLinksResponse>, ProblemHttpResult>> ConfirmAsync(
        long id,
        ConfirmCourierPaymentRequest? request,
        HttpContext http,
        PreppaDbContext db,
        CourierPaymentConfirmations confirmations,
        DeadlineSummary summary,
        IOptions<TelegramOptions> telegram,
        TimeProvider clock,
        CookViewer viewer,
        CancellationToken cancellationToken)
    {
        var result = await confirmations.ConfirmAsync(id, http.GetAuditActor(), cancellationToken, request?.Amount);
        return result.Error is null
            ? TypedResults.Ok(await AfterPaymentAsync(db, summary, telegram.Value, clock, viewer, id, cancellationToken))
            : Refusal(result);
    }

    private static async Task<Results<Ok<CookCourierLinksResponse>, ProblemHttpResult>> RejectAsync(
        long id,
        HttpContext http,
        PreppaDbContext db,
        CourierPaymentConfirmations confirmations,
        DeadlineSummary summary,
        IOptions<TelegramOptions> telegram,
        TimeProvider clock,
        CookViewer viewer,
        CancellationToken cancellationToken)
    {
        // The menu before the row goes: a rejected payment is deleted.
        var menuId = await PaymentMenuAsync(db, id, cancellationToken);
        var result = await confirmations.RejectAsync(id, http.GetAuditActor(), cancellationToken);
        return result.Error switch
        {
            CourierConfirmError.NotFound => NotFound(),
            CourierConfirmError.AlreadyConfirmed => CookProblems.Conflict("courier_payment_confirmed", "Already confirmed: it can no longer be rejected."),
            _ => TypedResults.Ok(await LoadAsync(db, summary, telegram.Value, clock, viewer, menuId!.Value, cancellationToken)),
        };
    }

    private static async Task<Results<Ok<CourierConfirmAllResponse>, ProblemHttpResult>> ConfirmAllAsync(
        long id,
        ConfirmCourierPaymentsRequest? request,
        HttpContext http,
        PreppaDbContext db,
        CourierPaymentConfirmations confirmations,
        CancellationToken cancellationToken)
    {
        if (!await db.CourierLinks.AnyAsync(link => link.Id == id, cancellationToken))
        {
            return NotFound();
        }

        if (request?.Payments is { } seen)
        {
            var payments = seen.Select(payment => new SeenCourierPayment(payment.Id, payment.Amount)).ToList();
            return await confirmations.ConfirmListedAsync(id, payments, http.GetAuditActor(), cancellationToken) is { } refused
                ? Refusal(refused)
                : TypedResults.Ok(new CourierConfirmAllResponse([.. seen.Select(payment => new CourierConfirmItem(payment.Id, null, null))]));
        }

        var results = await confirmations.ConfirmAllAsync(id, http.GetAuditActor(), cancellationToken);
        return TypedResults.Ok(new CourierConfirmAllResponse([.. results.Select(result => new CourierConfirmItem(
            result.PaymentId,
            result.Error switch
            {
                null => null,
                CourierConfirmError.ExceedsDebt => "courier_payment_exceeds_debt",
                CourierConfirmError.NotFound => "not_found",
                _ => "courier_payment_confirmed",
            },
            result.MaxAmount))]));
    }

    /// <summary>Why a payment was not confirmed; <c>paymentId</c> names it (one of a list).</summary>
    private static ProblemHttpResult Refusal(CourierConfirmResult result) => result.Error switch
    {
        CourierConfirmError.NotFound => NotFound(),
        CourierConfirmError.AmountChanged => CookProblems.AmountChanged(result.Amount, ("paymentId", result.PaymentId)),
        CourierConfirmError.ExceedsDebt => CookProblems.Conflict(
            "courier_payment_exceeds_debt", "The order now owes less than the courier entered.", ("maxAmount", result.MaxAmount), ("paymentId", result.PaymentId)),
        _ => throw new ArgumentOutOfRangeException(nameof(result), result.Error, null),
    };

    private static ProblemHttpResult NotFound() => CookProblems.Problem(StatusCodes.Status404NotFound, "not_found", "Not found.");

    private static Task<long?> PaymentMenuAsync(PreppaDbContext db, long paymentId, CancellationToken cancellationToken) =>
        db.Payments.Where(payment => payment.Id == paymentId && payment.CourierLinkId != null)
            .Join(db.CourierLinks, payment => payment.CourierLinkId, link => link.Id, (payment, link) => (long?)link.MenuId)
            .FirstOrDefaultAsync(cancellationToken);

    private static async Task<CookCourierLinksResponse> AfterPaymentAsync(
        PreppaDbContext db, DeadlineSummary summary, TelegramOptions telegram, TimeProvider clock, CookViewer viewer, long paymentId,
        CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        var menuId = await PaymentMenuAsync(db, paymentId, cancellationToken);
        return await LoadAsync(db, summary, telegram, clock, viewer, menuId!.Value, cancellationToken);
    }

    /// <summary>The URL the courier opens: <c>{MiniAppUrl}c/&lt;token&gt;</c> (decision 2; the Mini App routes it before Telegram sign-in).</summary>
    public static string? PageUrl(TelegramOptions telegram, string? token) =>
        token is null || string.IsNullOrEmpty(telegram.MiniAppUrl) ? null : telegram.MiniAppUrl.TrimEnd('/') + "/c/" + token;

    /// <summary>
    /// The courier screen for <paramref name="viewer"/>: an admin acting as the cook gets no link URL and a personal stop
    /// only as its customer (step 14 plan decisions 3 and 4; <see cref="CookAddressView.Hides"/>).
    /// </summary>
    private static async Task<CookCourierLinksResponse> LoadAsync(
        PreppaDbContext db,
        DeadlineSummary summary,
        TelegramOptions telegram,
        TimeProvider clock,
        CookViewer viewer,
        long menuId,
        CancellationToken cancellationToken)
    {
        var cookId = await db.DailyMenus.Where(menu => menu.Id == menuId).Select(menu => menu.CookId).SingleAsync(cancellationToken);
        var now = clock.GetUtcNow();
        var data = await summary.LoadAsync(menuId, cookId, cancellationToken);
        var links = await db.CourierLinks.AsNoTracking().Where(link => link.MenuId == menuId).OrderBy(link => link.Id).ToListAsync(cancellationToken);
        var totals = await new CourierReconciliation(db).ForMenuAsync(menuId, cancellationToken);
        var linkIds = links.Select(link => link.Id).ToList();
        var payments = await db.Payments.AsNoTracking()
            .Where(payment => payment.CourierLinkId != null && linkIds.Contains(payment.CourierLinkId.Value) && payment.OrderId != null)
            .OrderBy(payment => payment.Id)
            .Select(payment => new { payment.Id, payment.CourierLinkId, OrderId = payment.OrderId!.Value, payment.Amount, payment.Status, payment.CreatedAt })
            .ToListAsync(cancellationToken);
        var orders = data.Orders.ToDictionary(order => order.Id);
        var paymentOrders = payments.Select(payment => payment.OrderId).Where(orderId => !orders.ContainsKey(orderId)).ToList();
        var extra = await db.Orders.AsNoTracking().Where(order => paymentOrders.Contains(order.Id))
            .Join(db.CookCustomers, order => order.CookCustomerId, customer => customer.Id, (order, customer) => new { order.Id, order.AddressId, customer.User.FirstName })
            .ToDictionaryAsync(order => order.Id, cancellationToken);

        CookCourierLinkResponse Link(CourierLink link)
        {
            var state = CourierLinkRules.State(link, now);
            var total = totals.GetValueOrDefault(link.Id) ?? new CourierLinkTotals(link.Id, 0, 0, 0, 0, 0);
            return new CookCourierLinkResponse(
                link.Id, link.CourierName, state.ToString().ToLowerInvariant(),
                state == CourierLinkState.Active && !viewer.HidesPersonalAddresses ? PageUrl(telegram, link.Token) : null,
                link.AddressIds ?? [], link.CreatedAt, link.ExpiresAt, link.StartedAt,
                total.Expected, total.Marked, total.Pending, total.Confirmed, total.Difference, total.CookMarked,
                [.. payments.Where(payment => payment.CourierLinkId == link.Id).Select(payment =>
                {
                    var (addressId, name) = orders.TryGetValue(payment.OrderId, out var order)
                        ? (order.AddressId ?? 0, order.CustomerName)
                        : (extra[payment.OrderId].AddressId ?? 0, extra[payment.OrderId].FirstName);
                    return new CookCourierPaymentResponse(payment.Id, payment.OrderId, addressId, name, payment.Amount, payment.Status, payment.CreatedAt);
                })]);
        }

        var active = links.Where(link => CourierLinkRules.State(link, now) == CourierLinkState.Active).ToList();
        var addresses = data.CourierStops.Select(address =>
        {
            var hidden = CookAddressView.Hides(address.Kind, viewer);
            var here = data.CourierOrdersAt(address.Id).ToList();
            return new CookCourierAddressResponse(
                address.Id, address.Kind, hidden ? address.ContactName ?? string.Empty : address.Title,
                here.Count, here.Sum(order => order.CashToCollect),
                active.FirstOrDefault(link => CourierLinkRules.CoversAddress(link, address.Id))?.Id, hidden);
        }).ToList();
        return new CookCourierLinksResponse(addresses, [.. links.Select(Link)]);
    }
}
