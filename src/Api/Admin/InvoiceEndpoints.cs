using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Auth;
using Preppa.Api.Billing;
using Preppa.Domain.Cooks;
using Preppa.Domain.Finance;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Api.Admin;

/// <summary>"To'landi": only how the money came; the amount is always the invoice's whole amount (no partial payment).</summary>
public sealed record MarkInvoicePaidRequest(InvoicePaymentMethod? Method);

public sealed record CancelInvoiceRequest(string? Reason);

/// <param name="CookStatus">The cook's status after the action (trial/past_due may have become active).</param>
public sealed record InvoiceResponse(
    long Id,
    long CookId,
    long Amount,
    InvoiceStatus Status,
    DateTimeOffset? PaidAt,
    InvoicePaymentMethod? Method,
    CookStatus CookStatus);

/// <param name="Overdue">Pending and past its due time (the dashboard's "muddati o'tgan to'lov").</param>
public sealed record InvoiceListItem(
    long Id,
    long CookId,
    string CookName,
    CookStatus CookStatus,
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    long Amount,
    long MonthlyPrice,
    long PerOrderPrice,
    long OrderCount,
    InvoiceStatus Status,
    bool Overdue,
    DateTimeOffset DueAt,
    DateTimeOffset? PaidAt,
    InvoicePaymentMethod? Method,
    DateTimeOffset CreatedAt);

public sealed record InvoiceListResponse(IReadOnlyList<InvoiceListItem> Items, int Total, int Page, int PageSize);

/// <summary>
/// The owner's invoices (SPEC "Super-admin panel" 5, step 11; owner only, support has no billing): list, "to'landi",
/// cancel and remind (<see cref="InvoiceActions"/>). Admin code runs with no tenant: invoices are read with the tenant
/// filter ignored on purpose.
/// </summary>
public static class InvoiceEndpoints
{
    public const int PageSize = 50;

    public const int MaxReasonLength = 500;

    public static IEndpointRouteBuilder MapInvoiceEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/admin").RequireAuthorization(Policies.Owner);
        group.MapGet("invoices", ListAsync);
        group.MapPost("invoices/{id:long}/mark-paid", MarkPaidAsync);
        group.MapPost("invoices/{id:long}/cancel", CancelAsync);
        group.MapPost("invoices/{id:long}/remind", RemindAsync);
        return endpoints;
    }

    /// <param name="status"><c>pending</c>, <c>overdue</c> (pending past due), <c>paid</c> or <c>cancelled</c>.</param>
    /// <param name="period">The billed month, <c>yyyy-MM</c>.</param>
    private static async Task<Results<Ok<InvoiceListResponse>, ValidationProblem>> ListAsync(
        [Microsoft.AspNetCore.Mvc.FromQuery] string? status,
        [Microsoft.AspNetCore.Mvc.FromQuery] string? period,
        [Microsoft.AspNetCore.Mvc.FromQuery] long? cookId,
        [Microsoft.AspNetCore.Mvc.FromQuery] int? page,
        PreppaDbContext db,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        if (status is not (null or "" or "pending" or "overdue" or "paid" or "cancelled"))
        {
            errors["status"] = ["pending, overdue, paid or cancelled."];
        }

        DateOnly? month = null;
        if (!string.IsNullOrEmpty(period))
        {
            if (DateOnly.TryParseExact(period + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start))
            {
                month = start;
            }
            else
            {
                errors["period"] = ["yyyy-MM."];
            }
        }

        if (page is < 1)
        {
            errors["page"] = ["From 1."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var now = time.GetUtcNow();
        var query = db.Invoices.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking();
        if (cookId is { } id)
        {
            query = query.Where(invoice => invoice.CookId == id);
        }

        if (month is { } m)
        {
            query = query.Where(invoice => invoice.PeriodStart == m);
        }

        query = status switch
        {
            "pending" => query.Where(invoice => invoice.Status == InvoiceStatus.Pending),
            "overdue" => query.Where(invoice => invoice.Status == InvoiceStatus.Pending && invoice.DueAt < now),
            "paid" => query.Where(invoice => invoice.Status == InvoiceStatus.Paid),
            "cancelled" => query.Where(invoice => invoice.Status == InvoiceStatus.Cancelled),
            _ => query,
        };

        var number = page ?? 1;
        var total = await query.CountAsync(cancellationToken);
        var cooks = db.Cooks.IgnoreQueryFilters([TenantFilter.Name]);
        var items = await query
            .OrderByDescending(invoice => invoice.Status == InvoiceStatus.Pending && invoice.DueAt < now)
            .ThenByDescending(invoice => invoice.Status == InvoiceStatus.Pending)
            .ThenByDescending(invoice => invoice.PeriodStart)
            .ThenByDescending(invoice => invoice.Id)
            .Skip((number - 1) * PageSize)
            .Take(PageSize)
            .Join(cooks, invoice => invoice.CookId, cook => cook.Id, (invoice, cook) => new InvoiceListItem(
                invoice.Id, invoice.CookId, cook.DisplayName, cook.Status, invoice.PeriodStart, invoice.PeriodEnd, invoice.Amount,
                invoice.MonthlyPrice, invoice.PerOrderPrice, invoice.OrderCount, invoice.Status,
                invoice.Status == InvoiceStatus.Pending && invoice.DueAt < now, invoice.DueAt, invoice.PaidAt, invoice.Method,
                invoice.CreatedAt))
            .ToListAsync(cancellationToken);
        return TypedResults.Ok(new InvoiceListResponse(items, total, number, PageSize));
    }

    private static async Task<Results<Ok<InvoiceResponse>, NotFound, Conflict, BadRequest>> MarkPaidAsync(
        long id, MarkInvoicePaidRequest request, ClaimsPrincipal user, InvoiceActions actions, CancellationToken cancellationToken)
    {
        // A missing method must not fall back to the enum's first member (cash).
        if (request.Method is not { } method)
        {
            return TypedResults.BadRequest();
        }

        return Map(await actions.MarkPaidAsync(id, method, user.GetUserId(), cancellationToken));
    }

    private static async Task<Results<Ok<InvoiceResponse>, NotFound, Conflict, ValidationProblem>> CancelAsync(
        long id, CancelInvoiceRequest request, ClaimsPrincipal user, InvoiceActions actions, CancellationToken cancellationToken)
    {
        var reason = request.Reason?.Trim();
        if (string.IsNullOrEmpty(reason) || reason.Length > MaxReasonLength)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["reason"] = [$"From 1 to {MaxReasonLength} characters."] });
        }

        return (await actions.CancelAsync(id, reason, user.GetUserId(), cancellationToken)) switch
        {
            { Outcome: InvoiceActionOutcome.NotFound } => TypedResults.NotFound(),
            { Outcome: InvoiceActionOutcome.Conflict } => TypedResults.Conflict(),
            var done => TypedResults.Ok(Response(done)),
        };
    }

    private static async Task<Results<Ok<InvoiceResponse>, NotFound, Conflict, BadRequest>> RemindAsync(
        long id, ClaimsPrincipal user, InvoiceActions actions, CancellationToken cancellationToken) =>
        Map(await actions.RemindAsync(id, user.GetUserId(), cancellationToken));

    private static Results<Ok<InvoiceResponse>, NotFound, Conflict, BadRequest> Map(InvoiceActionResult result) => result.Outcome switch
    {
        InvoiceActionOutcome.NotFound => TypedResults.NotFound(),
        InvoiceActionOutcome.Conflict => TypedResults.Conflict(),
        _ => TypedResults.Ok(Response(result)),
    };

    private static InvoiceResponse Response(InvoiceActionResult result)
    {
        var invoice = result.Invoice!;
        return new InvoiceResponse(invoice.Id, invoice.CookId, invoice.Amount, invoice.Status, invoice.PaidAt, invoice.Method, result.CookStatus!.Value);
    }
}
