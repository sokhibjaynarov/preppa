using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Finance;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Api.Billing;

/// <summary>
/// The one billing recovery rule (plan decisions 6, 11): a trial cook who has paid becomes active ("birinchi to'lovdan
/// keyin"), and a past_due cook becomes active once no pending invoice is past its due time. Used by "to'landi" and
/// "bekor qilish" (<see cref="InvoiceActions"/>) and by "Blokdan chiqarish", which restores the status from before the
/// block and then applies this rule, so a debt paid during the block does not leave the cook past_due.
/// </summary>
public static class CookStatusRecovery
{
    /// <param name="paid">The cook has paid: this payment ("to'landi"), or any paid invoice (unblock).</param>
    /// <param name="overdue">A pending invoice of the cook is past its due time (<see cref="HasOverdueAsync"/>).</param>
    public static CookStatus Next(CookStatus status, bool paid, bool overdue) => status switch
    {
        CookStatus.Trial when paid => CookStatus.Active,
        CookStatus.PastDue when !overdue => CookStatus.Active,
        _ => status,
    };

    public static Task<bool> HasOverdueAsync(OshpazimDbContext db, long cookId, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.Invoices.IgnoreQueryFilters([TenantFilter.Name])
            .AnyAsync(invoice => invoice.CookId == cookId && invoice.Status == InvoiceStatus.Pending && invoice.DueAt < now, cancellationToken);

    public static Task<bool> HasPaidAsync(OshpazimDbContext db, long cookId, CancellationToken cancellationToken) =>
        db.Invoices.IgnoreQueryFilters([TenantFilter.Name])
            .AnyAsync(invoice => invoice.CookId == cookId && invoice.Status == InvoiceStatus.Paid, cancellationToken);
}
