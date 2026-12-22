using System.Globalization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Auth;
using Preppa.Domain;
using Preppa.Domain.Cooks;
using Preppa.Domain.Orders;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Api.Admin;

public sealed record AdminOrderQuery(string? From, string? To, long? CookId, string? Status, string? Paid, string? AddressKind, int? Page);

/// <summary>Where an order goes, as the list shows it: the kind of its address, or <c>pickup</c> for an order that has none.</summary>
public enum OrderAddressKind
{
    Shared,
    Personal,
    Pickup,
}

/// <summary>
/// One order row of the platform list. The address comes from the order's snapshot; only a shared address has a name here,
/// a personal one is just "personal" (SPEC: personal addresses never reach support or the owner). No phone, no address text.
/// </summary>
public sealed record AdminOrderDto(
    long Id,
    string MenuDate,
    long CookId,
    string CookName,
    OrderAddressKind AddressKind,
    string? AddressName,
    string CustomerName,
    long Total,
    OrderStatus Status,
    PaidStatus PaidStatus,
    OrderPaymentMethod PaymentMethod);

/// <summary><c>Total</c> counts the matched orders, <c>Sum</c> is their GMV (cancelled orders excluded).</summary>
public sealed record AdminOrderPage(IReadOnlyList<AdminOrderDto> Items, int Total, long Sum);

/// <summary>"Buyurtmalar": every order of every cook for a menu-date range of at most 92 days, newest menu first, 50 per page.</summary>
public static class AdminOrderEndpoints
{
    public const int PageSize = 50;
    public const int MaxDays = 92;

    private const string PickupKind = "pickup";

    private static readonly string[] Filters = [TenantFilter.Name];

    private static readonly Dictionary<string, OrderStatus> Statuses = new()
    {
        ["accepted"] = OrderStatus.Accepted,
        ["preparing"] = OrderStatus.Preparing,
        ["on_the_way"] = OrderStatus.OnTheWay,
        ["delivered"] = OrderStatus.Delivered,
        ["cancelled"] = OrderStatus.Cancelled,
    };

    private static readonly Dictionary<string, PaidStatus> PaidStatuses = new()
    {
        ["paid"] = PaidStatus.Paid,
        ["unpaid"] = PaidStatus.Unpaid,
    };

    private static readonly Dictionary<string, AddressKind> Kinds = new()
    {
        ["shared"] = AddressKind.Shared,
        ["personal"] = AddressKind.Personal,
    };

    public static IEndpointRouteBuilder MapAdminOrderEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGroup("/api/admin").RequireAuthorization(Policies.Admin).MapGet("orders", ListAsync);
        return endpoints;
    }

    private static async Task<Results<Ok<AdminOrderPage>, ValidationProblem>> ListAsync(
        [AsParameters] AdminOrderQuery query, PreppaDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var from = ParseDate(query.From, "from", errors);
        var to = ParseDate(query.To, "to", errors);
        if (errors.Count == 0)
        {
            if (from is null && to is null)
            {
                to = TashkentTime.Today(time.GetUtcNow());
                from = to.Value.AddDays(-6);
            }
            else if (from is null || to is null)
            {
                errors[from is null ? "from" : "to"] = ["from and to must be given together."];
            }
            else if (from > to)
            {
                errors["to"] = ["to must not be before from."];
            }
            else if (to.Value.DayNumber - from.Value.DayNumber + 1 > MaxDays)
            {
                errors["to"] = [$"The range must not be longer than {MaxDays} days."];
            }
        }

        var status = ParseChoice(query.Status, "status", Statuses, errors);
        var paid = ParseChoice(query.Paid, "paid", PaidStatuses, errors);
        // "pickup" is not a kind of address: such an order has none (its snapshot holds the cook's pickup place).
        var pickupOnly = query.AddressKind == PickupKind;
        var kind = pickupOnly ? null : ParseChoice(query.AddressKind, "addressKind", Kinds, errors);
        if (query.Page is < 1)
        {
            errors["page"] = ["page must be 1 or more."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var start = from!.Value;
        var end = to!.Value;
        var menus = db.DailyMenus.IgnoreQueryFilters(Filters);
        var rows = db.Orders.IgnoreQueryFilters(Filters).AsNoTracking()
            .Where(order => menus.Any(menu => menu.Id == order.MenuId && menu.Date >= start && menu.Date <= end));
        if (query.CookId is { } cookId)
        {
            rows = rows.Where(order => order.CookId == cookId);
        }

        if (status is { } wantedStatus)
        {
            rows = rows.Where(order => order.Status == wantedStatus);
        }

        if (paid is { } wantedPaid)
        {
            rows = rows.Where(order => order.PaidStatus == wantedPaid);
        }

        if (pickupOnly)
        {
            rows = rows.Where(order => order.Fulfillment == OrderFulfillment.Pickup);
        }

        if (kind is { } wantedKind)
        {
            // The kind of an address never changes, so the live row answers the filter; what is shown comes from the snapshot.
            var addresses = db.Addresses.IgnoreQueryFilters(Filters);
            rows = rows.Where(order => addresses.Any(address => address.Id == order.AddressId && address.Kind == wantedKind));
        }

        var total = await rows.CountAsync(cancellationToken);
        var sum = await rows.Where(order => order.Status != OrderStatus.Cancelled).SumAsync(order => (long?)order.Total, cancellationToken) ?? 0;

        var skip = (int)Math.Min((long)((query.Page ?? 1) - 1) * PageSize, int.MaxValue);
        var profiles = db.CookCustomers.IgnoreQueryFilters(Filters);
        var cooks = db.Cooks.IgnoreQueryFilters(Filters);
        var raw = await rows
            .Select(order => new
            {
                order.Id,
                MenuDate = menus.Where(menu => menu.Id == order.MenuId).Select(menu => menu.Date).First(),
                order.CookId,
                CookName = cooks.Where(cook => cook.Id == order.CookId).Select(cook => cook.DisplayName).First(),
                order.AddressSnapshot,
                order.Fulfillment,
                CustomerName = profiles.Where(profile => profile.Id == order.CookCustomerId).Select(profile => profile.User.FirstName).First(),
                order.Total,
                order.Status,
                order.PaidStatus,
                order.PaymentMethod,
            })
            .OrderByDescending(row => row.MenuDate).ThenByDescending(row => row.Id)
            .Skip(skip).Take(PageSize)
            .ToListAsync(cancellationToken);

        var items = raw.Select(row =>
        {
            var snapshot = AddressSnapshot.Parse(row.AddressSnapshot);
            var pickup = row.Fulfillment == OrderFulfillment.Pickup;
            var shared = !pickup && snapshot.Kind == AddressKind.Shared;
            return new AdminOrderDto(
                row.Id,
                row.MenuDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                row.CookId,
                row.CookName,
                pickup ? OrderAddressKind.Pickup : shared ? OrderAddressKind.Shared : OrderAddressKind.Personal,
                shared ? snapshot.Name : null,
                row.CustomerName,
                row.Total,
                row.Status,
                row.PaidStatus,
                row.PaymentMethod);
        }).ToList();
        return TypedResults.Ok(new AdminOrderPage(items, total, sum));
    }

    private static T? ParseChoice<T>(string? value, string name, Dictionary<string, T> choices, Dictionary<string, string[]> errors)
        where T : struct
    {
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        if (choices.TryGetValue(value, out var parsed))
        {
            return parsed;
        }

        errors[name] = [$"{name} must be one of: {string.Join(", ", choices.Keys)}."];
        return null;
    }

    private static DateOnly? ParseDate(string? value, string name, Dictionary<string, string[]> errors)
    {
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        if (DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return date;
        }

        errors[name] = [$"{name} must be a date like 2026-12-31."];
        return null;
    }
}
