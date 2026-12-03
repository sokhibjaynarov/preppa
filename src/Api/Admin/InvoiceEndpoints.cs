using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Auth;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Platform;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Conventions;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Api.Admin;

public sealed record MarkInvoicePaidRequest(PaymentMethod? Method);

public sealed record InvoiceResponse(
    long Id,
    long CookId,
    long Amount,
    InvoiceStatus Status,
    DateTimeOffset? PaidAt,
    PaymentMethod? Method);

public static class InvoiceEndpoints
{
    /// <summary>
    /// <c>POST /api/admin/invoices/{id}/mark-paid</c>: owner only. Admin code runs with no tenant,
    /// so the invoice is read with the tenant filter ignored on purpose.
    /// </summary>
    public static IEndpointRouteBuilder MapInvoiceEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/admin").RequireAuthorization(Policies.Admin);

        group.MapPost("invoices/{id:long}/mark-paid", MarkPaidAsync).RequireAuthorization(Policies.Owner);

        return endpoints;
    }

    private static async Task<Results<Ok<InvoiceResponse>, NotFound, Conflict, BadRequest>> MarkPaidAsync(
        long id,
        MarkInvoicePaidRequest request,
        ClaimsPrincipal user,
        OshpazimDbContext db,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        // A missing method must not fall back to the enum's first member (cash).
        if (request.Method is not { } method)
        {
            return TypedResults.BadRequest();
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var invoice = await db.Invoices
            .IgnoreQueryFilters([TenantFilter.Name])
            .AsNoTracking()
            .SingleOrDefaultAsync(i => i.Id == id, cancellationToken);
        if (invoice is null)
        {
            return TypedResults.NotFound();
        }

        if (invoice.Status != InvoiceStatus.Pending)
        {
            return TypedResults.Conflict();
        }

        var before = Snapshot(invoice);
        var paidAt = time.GetUtcNow();

        // Compare-and-set: only one concurrent request moves the invoice out of pending.
        var updated = await db.Invoices
            .IgnoreQueryFilters([TenantFilter.Name])
            .Where(i => i.Id == id && i.Status == InvoiceStatus.Pending)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(i => i.Status, InvoiceStatus.Paid)
                    .SetProperty(i => i.PaidAt, paidAt)
                    .SetProperty(i => i.Method, method),
                cancellationToken);
        if (updated == 0)
        {
            return TypedResults.Conflict();
        }

        invoice.Status = InvoiceStatus.Paid;
        invoice.PaidAt = paidAt;
        invoice.Method = method;

        // The audit row commits with the status change; its "before" is the state we transitioned from.
        db.AuditLog.Add(new AuditLogEntry
        {
            ActorType = AuditActorType.Owner,
            ActorUserId = user.GetUserId(),
            CookId = invoice.CookId,
            Action = "invoice.mark_paid",
            Entity = "invoice",
            EntityId = invoice.Id.ToString(CultureInfo.InvariantCulture),
            Before = before,
            After = Snapshot(invoice),
        });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return TypedResults.Ok(new InvoiceResponse(invoice.Id, invoice.CookId, invoice.Amount, invoice.Status, invoice.PaidAt, invoice.Method));
    }

    private static string Snapshot(Invoice invoice) => JsonSerializer.Serialize(new Dictionary<string, object?>
    {
        ["status"] = SnakeCaseEnum.ToSnakeCase(invoice.Status.ToString()),
        ["paid_at"] = invoice.PaidAt,
        ["method"] = invoice.Method is { } method ? SnakeCaseEnum.ToSnakeCase(method.ToString()) : null,
    });
}
