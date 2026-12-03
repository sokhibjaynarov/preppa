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

public sealed record MarkInvoicePaidRequest(PaymentMethod Method);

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

    private static async Task<Results<Ok<InvoiceResponse>, NotFound, Conflict>> MarkPaidAsync(
        long id,
        MarkInvoicePaidRequest request,
        ClaimsPrincipal user,
        OshpazimDbContext db,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        var invoice = await db.Invoices
            .IgnoreQueryFilters([TenantFilter.Name])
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
        invoice.Status = InvoiceStatus.Paid;
        invoice.PaidAt = time.GetUtcNow();
        invoice.Method = request.Method;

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

        // One SaveChanges: the status change and its audit row commit together.
        await db.SaveChangesAsync(cancellationToken);

        return TypedResults.Ok(new InvoiceResponse(invoice.Id, invoice.CookId, invoice.Amount, invoice.Status, invoice.PaidAt, invoice.Method));
    }

    private static string Snapshot(Invoice invoice) => JsonSerializer.Serialize(new Dictionary<string, object?>
    {
        ["status"] = SnakeCaseEnum.ToSnakeCase(invoice.Status.ToString()),
        ["paid_at"] = invoice.PaidAt,
        ["method"] = invoice.Method is { } method ? SnakeCaseEnum.ToSnakeCase(method.ToString()) : null,
    });
}
