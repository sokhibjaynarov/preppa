using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Auth;
using Oshpazim.Domain;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Finance;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Api.Admin;

/// <param name="Month">The Tashkent month's first day.</param>
/// <param name="Received">Paid invoices by the Tashkent month of <c>paid_at</c>.</param>
/// <param name="Billed">Invoices for this month (pending or paid, not cancelled), by the billed period.</param>
public sealed record BillingReportMonth(DateOnly Month, long Received, long Billed);

/// <param name="Amount">The overdue sum.</param>
/// <param name="Invoices">How many overdue invoices.</param>
public sealed record BillingDebtor(long CookId, string CookName, CookStatus CookStatus, long Amount, int Invoices, DateTimeOffset OldestDueAt);

/// <param name="Months">Newest first, the current month included.</param>
/// <param name="Expected">Pending, not yet past due.</param>
/// <param name="Arrears">Pending past due (<see cref="BillingRules.IsOverdue"/>): the dashboard's "muddati o'tgan to'lov".</param>
public sealed record BillingReportResponse(
    IReadOnlyList<BillingReportMonth> Months, long Expected, long Arrears, IReadOnlyList<BillingDebtor> Debtors);

/// <summary>The owner's receipts report (SPEC "Super-admin panel" 5 "Billing", step 11). Cancelled invoices count nowhere.</summary>
public static class BillingReport
{
    public const int DefaultMonths = 12;

    public const int MaxMonths = 36;

    public static IEndpointRouteBuilder MapBillingReportEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGroup("/api/admin").RequireAuthorization(Policies.Owner).MapGet("billing/report", GetAsync);
        return endpoints;
    }

    private static async Task<Results<Ok<BillingReportResponse>, ValidationProblem>> GetAsync(
        int? months, OshpazimDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        if (months is < 1 or > MaxMonths)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["months"] = [$"From 1 to {MaxMonths}."] });
        }

        return TypedResults.Ok(await BuildAsync(db, time.GetUtcNow(), months ?? DefaultMonths, null, cancellationToken));
    }

    /// <param name="onlyCookIds">Only these cooks (tests share one database); null: every cook.</param>
    public static async Task<BillingReportResponse> BuildAsync(
        OshpazimDbContext db, DateTimeOffset now, int months, IReadOnlyCollection<long>? onlyCookIds, CancellationToken cancellationToken)
    {
        var today = TashkentTime.Today(now);
        var newest = new DateOnly(today.Year, today.Month, 1);
        var oldest = newest.AddMonths(-(months - 1));
        var since = TashkentTime.At(oldest, TimeOnly.MinValue);
        var ids = onlyCookIds?.ToList();
        var invoices = db.Invoices.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .Where(invoice => ids == null || ids.Contains(invoice.CookId));

        var paid = await invoices
            .Where(invoice => invoice.Status == InvoiceStatus.Paid && invoice.PaidAt >= since)
            .Select(invoice => new { invoice.Amount, PaidAt = invoice.PaidAt!.Value })
            .ToListAsync(cancellationToken);
        var received = paid
            .GroupBy(invoice => MonthOf(TashkentTime.Today(invoice.PaidAt)))
            .ToDictionary(group => group.Key, group => group.Sum(invoice => invoice.Amount));

        var billed = await invoices
            .Where(invoice => invoice.Status != InvoiceStatus.Cancelled && invoice.PeriodStart >= oldest)
            .GroupBy(invoice => invoice.PeriodStart)
            .Select(group => new { group.Key, Amount = group.Sum(invoice => invoice.Amount) })
            .ToDictionaryAsync(row => row.Key, row => row.Amount, cancellationToken);

        var pending = await invoices
            .Where(invoice => invoice.Status == InvoiceStatus.Pending)
            .Join(db.Cooks.IgnoreQueryFilters([TenantFilter.Name]), invoice => invoice.CookId, cook => cook.Id,
                (invoice, cook) => new { invoice.CookId, cook.DisplayName, cook.Status, invoice.Amount, invoice.DueAt })
            .ToListAsync(cancellationToken);
        var overdue = pending.Where(invoice => BillingRules.IsOverdue(invoice.DueAt, now)).ToList();

        return new BillingReportResponse(
            [.. Enumerable.Range(0, months).Select(back => newest.AddMonths(-back))
                .Select(month => new BillingReportMonth(month, received.GetValueOrDefault(month), billed.GetValueOrDefault(month)))],
            Expected: pending.Where(invoice => !BillingRules.IsOverdue(invoice.DueAt, now)).Sum(invoice => invoice.Amount),
            Arrears: overdue.Sum(invoice => invoice.Amount),
            Debtors: [.. overdue
                .GroupBy(invoice => (invoice.CookId, invoice.DisplayName, invoice.Status))
                .Select(group => new BillingDebtor(
                    group.Key.CookId, group.Key.DisplayName, group.Key.Status, group.Sum(invoice => invoice.Amount), group.Count(),
                    group.Min(invoice => invoice.DueAt)))
                .OrderByDescending(debtor => debtor.Amount)
                .ThenBy(debtor => debtor.OldestDueAt)]);
    }

    private static DateOnly MonthOf(DateOnly date) => new(date.Year, date.Month, 1);
}
