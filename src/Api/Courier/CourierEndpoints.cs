using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Auth;
using Preppa.Api.Cooks;
using Preppa.Api.Deadlines;
using Preppa.Domain.Cooks;
using Preppa.Domain.Delivery;
using Preppa.Domain.Finance;
using Preppa.Domain.Orders;
using Preppa.Infrastructure.Courier;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Api.Courier;

/// <summary>
/// The courier's page API (SPEC "Kuryer" 3–6, step 13): anonymous routes behind <see cref="CourierScopeFilter"/>,
/// each narrowed to the link's cook, menu and addresses. Actions answer with the fresh page. An order or address
/// outside the link is 404 <c>not_found</c>, whether or not it exists. Answers are not cached and send no referrer.
/// </summary>
public static class CourierEndpoints
{
    public const string Prefix = "/api/courier";

    public static IServiceCollection AddCourier(this IServiceCollection services)
    {
        services.AddOptions<CourierOptions>().BindConfiguration(CourierOptions.SectionName)
            .Validate(options => options.PermitsPerMinute > 0 && options.UnknownTokenPermitsPerMinute > 0, "Courier limits must be above 0.")
            .ValidateOnStart();
        services.AddSingleton<CourierMissLimiter>();
        services.AddScoped<CourierScopeFilter>();
        services.AddScoped<CourierPage>();
        services.AddScoped<CourierNotifications>();
        return services;
    }

    /// <summary>Every courier answer, the 404s and 429s included: not stored by any cache, no referrer sent on.</summary>
    public static IApplicationBuilder UseCourierHeaders(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments(Prefix, StringComparison.Ordinal))
            {
                context.Response.Headers.CacheControl = "no-store";
                context.Response.Headers["Referrer-Policy"] = "no-referrer";
            }

            await next(context);
        });

    /// <summary>The <see cref="RateLimits.Courier"/> partition: the token's hash (the raw token is kept nowhere).</summary>
    public static string PartitionKey(HttpContext context)
    {
        var token = context.Request.Headers[CourierScopeFilter.Header].ToString();
        return CourierLinkRules.LooksLikeToken(token)
            ? "courier:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)))
            : "courier:malformed";
    }

    public static IEndpointRouteBuilder MapCourierEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Prefix).AllowAnonymous().LimitByAddress(AddressLimit.Courier).RequireRateLimiting(RateLimits.Courier)
            .AddEndpointFilter<CourierScopeFilter>();
        group.MapGet("page", PageAsync);
        group.MapPost("depart", DepartAsync);
        group.MapPost("deliver", DeliverAsync);
        group.MapPost("cash", CashAsync);
        return endpoints;
    }

    private static async Task<Ok<CourierPageResponse>> PageAsync(HttpContext http, CourierPage page, CancellationToken cancellationToken) =>
        TypedResults.Ok(await page.LoadAsync(CourierScopeFilter.ScopeOf(http), cancellationToken));

    private static async Task<Ok<CourierPageResponse>> DepartAsync(
        HttpContext http, PreppaDbContext db, TimeProvider clock, CourierPage page, CourierNotifications notifications, CancellationToken cancellationToken)
    {
        var scope = CourierScopeFilter.ScopeOf(http);
        await new CourierDeliveries(db, clock).DepartAsync(
            scope, (changed, ct) => notifications.TellAsync(scope.CookId, changed, CourierNotifications.OnTheWay, ct), cancellationToken);
        return TypedResults.Ok(await page.LoadAsync(scope, cancellationToken));
    }

    private static async Task<Results<Ok<CourierPageResponse>, ProblemHttpResult>> DeliverAsync(
        CourierDeliverRequest request,
        HttpContext http,
        PreppaDbContext db,
        TimeProvider clock,
        CourierPage page,
        CourierNotifications notifications,
        CancellationToken cancellationToken)
    {
        var scope = CourierScopeFilter.ScopeOf(http);
        var result = await new CourierDeliveries(db, clock).DeliverAsync(
            scope, request.OrderIds, request.AddressId,
            (changed, ct) => notifications.TellAsync(scope.CookId, changed, CourierNotifications.Delivered, ct), cancellationToken);
        if (result.Error is not null)
        {
            return NotFound();
        }

        return TypedResults.Ok(await page.LoadAsync(scope, cancellationToken));
    }

    private static async Task<Results<Ok<CourierPageResponse>, ProblemHttpResult>> CashAsync(
        CourierCashRequest request, HttpContext http, PreppaDbContext db, TimeProvider clock, CourierPage page, CancellationToken cancellationToken)
    {
        var scope = CourierScopeFilter.ScopeOf(http);
        var result = await new CourierCash(db, clock).EnterAsync(scope, request.OrderId, request.Amount, request.ClientRequestId, cancellationToken);
        switch (result.Error)
        {
            case CourierCashError.NotFound:
                return NotFound();
            case CourierCashError.InvalidAmount:
                return CookProblems.BadRequest("invalid_amount", "A whole amount above 0.");
            case CourierCashError.NotCash:
                return CookProblems.Conflict("courier_not_cash", "This order is not paid in cash.");
            case CourierCashError.NothingOwed:
                return CookProblems.Conflict("courier_nothing_owed", "Nothing is left to collect for this order.");
            case CourierCashError.ExceedsRemaining:
                return CookProblems.Conflict("courier_cash_exceeds_remaining", "More than is left to collect.", ("remaining", result.Remaining));
            case CourierCashError.RequestIdInUse:
                return CookProblems.Conflict("request_id_in_use", "This request id belongs to another payment.");
        }

        db.ChangeTracker.Clear();
        return TypedResults.Ok(await page.LoadAsync(scope, cancellationToken));
    }

    private static ProblemHttpResult NotFound() => CookProblems.Problem(StatusCodes.Status404NotFound, "not_found", "Not found.");
}

/// <summary>Builds <see cref="CourierPageResponse"/> for a scope: the summary's stops and phone rule, narrowed to the link.</summary>
public sealed class CourierPage(PreppaDbContext db, DeadlineSummary summary)
{
    public async Task<CourierPageResponse> LoadAsync(CourierScope scope, CancellationToken cancellationToken)
    {
        var data = await summary.LoadAsync(scope.MenuId, scope.CookId, cancellationToken);
        // Taxi and pickup orders never reach the courier (step 19); a stop left with only taxi orders is not a stop.
        var orders = data.Orders.Where(order => order.Fulfillment == OrderFulfillment.Delivery
            && order.AddressId is long addressId && scope.Covers(addressId)).ToList();
        var taxiOnly = data.Orders.Where(order => order.AddressId is not null).GroupBy(order => order.AddressId!.Value)
            .Where(group => group.All(order => order.Fulfillment == OrderFulfillment.Taxi)).Select(group => group.Key).ToHashSet();
        var ids = orders.Select(order => order.Id).ToList();
        var statuses = await db.Orders.Where(order => ids.Contains(order.Id))
            .ToDictionaryAsync(order => order.Id, order => order.Status, cancellationToken);
        var paid = await db.LedgerEntries
            .Where(entry => entry.OrderId != null && ids.Contains(entry.OrderId.Value)
                && (entry.Type == LedgerEntryType.Payment || entry.Type == LedgerEntryType.Refund))
            .GroupBy(entry => entry.OrderId!.Value)
            .Select(group => new { OrderId = group.Key, Paid = group.Sum(entry => entry.Amount) })
            .ToDictionaryAsync(row => row.OrderId, row => row.Paid, cancellationToken);
        var pending = await db.Payments
            .Where(payment => payment.OrderId != null && ids.Contains(payment.OrderId.Value) && payment.Status == PaymentStatus.Pending)
            .ToDictionaryAsync(payment => payment.OrderId!.Value, payment => payment.Amount, cancellationToken);
        var link = await db.CourierLinks.Where(row => row.Id == scope.LinkId).Select(row => new { row.StartedAt }).SingleAsync(cancellationToken);
        var cook = await db.Cooks.Where(row => row.Id == scope.CookId)
            .Select(row => new { row.DisplayName, Language = row.Owner == null ? Cook.LanguageWithoutOwner : row.Owner.Language })
            .SingleAsync(cancellationToken);

        CourierOrderResponse Order(SummaryOrder order)
        {
            var cash = order.PaymentMethod == OrderPaymentMethod.Cash;
            var remaining = cash ? Math.Max(0, order.Total - paid.GetValueOrDefault(order.Id)) : 0;
            return new CourierOrderResponse(
                order.Id, order.CustomerName, [.. order.Lines.Select(line => new CourierLineResponse(line.Name, line.Qty))],
                statuses[order.Id], cash, remaining, pending.TryGetValue(order.Id, out var marked) ? marked : null);
        }

        var stops = data.AddressesInOrder.Where(address => scope.Covers(address.Id) && !taxiOnly.Contains(address.Id)).Select(address =>
        {
            var here = orders.Where(order => order.AddressId == address.Id)
                .OrderBy(order => order.CustomerName, StringComparer.Ordinal).ThenBy(order => order.Id)
                .Select(Order).ToList();
            return new CourierStopResponse(
                address.Id, address.Kind, address.Name, address.Lat, address.Lng, Blank(address.AddressText), Blank(address.Entrance),
                Blank(address.Floor), Blank(address.Apartment), Blank(address.Landmark), Blank(address.Note), Blank(address.ContactName),
                Blank(address.ContactPhone), here.Sum(order => order.Remaining), here);
        }).ToList();

        return new CourierPageResponse(
            cook.Language.ToString().ToLowerInvariant(), cook.DisplayName, scope.CourierName, data.Menu.Date, scope.ExpiresAt,
            link.StartedAt is not null, stops);
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
