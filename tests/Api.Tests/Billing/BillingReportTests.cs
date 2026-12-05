using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Admin;
using Oshpazim.Domain;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using static Oshpazim.Api.Tests.Billing.BillingSeed;
using static Oshpazim.Api.Tests.Owner.StatsSeed;
using Ct2 = Oshpazim.Api.Tests.Billing.BillingSeed;

namespace Oshpazim.Api.Tests.Billing;

/// <summary>
/// The owner's receipts report (SPEC "Super-admin panel" 5 "Billing": "tushum hisoboti"; plan Task 8): money received
/// by the Tashkent month it was paid in, what is expected (pending, not yet due), the arrears (pending past due, the
/// same figure as the dashboard's "muddati o'tgan to'lov"), and the debtors. Cancelled invoices count nowhere.
/// </summary>
[Collection(BillingCollection.Name)]
public sealed class BillingReportTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    private static CancellationToken Ct => Ct2.Ct;

    [Fact]
    public async Task Report_ReceiptsByTashkentMonth_ExpectedArrearsDebtors_MatchesTheDashboard()
    {
        var now = DateTimeOffset.UtcNow;
        var thisMonth = new DateOnly(TashkentTime.Today(now).Year, TashkentTime.Today(now).Month, 1);
        var lastMonth = thisMonth.AddMonths(-1);
        var monthStart = TashkentTime.At(thisMonth, TimeOnly.MinValue);

        var debtor = await CookAsync(Services, CookStatus.PastDue, name: "Qarzdor " + Guid.NewGuid().ToString("N")[..6]);
        var payer = await CookAsync(Services, CookStatus.Active);
        long[] ids = [debtor.CookId, payer.CookId];

        // Paid 02:00 Tashkent on the 1st (21:00 UTC the day before): this month's receipt, not last month's.
        var early = await InvoiceAsync(Services, payer.CookId, lastMonth.AddMonths(-1), now.AddDays(-40), amount: 100_000, status: InvoiceStatus.Paid);
        await PaidAtAsync(early.Id, monthStart.AddHours(2));
        var late = await InvoiceAsync(Services, payer.CookId, lastMonth.AddMonths(-2), now.AddDays(-70), amount: 70_000, status: InvoiceStatus.Paid);
        await PaidAtAsync(late.Id, monthStart.AddMinutes(-1));
        await InvoiceAsync(Services, payer.CookId, lastMonth, now.AddDays(3), amount: 120_000);                // expected
        await InvoiceAsync(Services, debtor.CookId, lastMonth, now.AddDays(-2), amount: 150_000);              // overdue
        await InvoiceAsync(Services, debtor.CookId, lastMonth.AddMonths(-1), now.AddDays(-30), amount: 50_000); // overdue
        var cancelled = await InvoiceAsync(Services, debtor.CookId, lastMonth.AddMonths(-2), now.AddDays(-60), amount: 999_000);
        await WithDbAsync(Services, db => db.Invoices.IgnoreQueryFilters([TenantFilter.Name]).Where(row => row.Id == cancelled.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.Status, InvoiceStatus.Cancelled), Ct));

        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        var report = await BillingReport.BuildAsync(db, now, 12, ids, Ct);

        Assert.Equal(12, report.Months.Count);
        Assert.Equal(thisMonth, report.Months[0].Month);
        Assert.Equal(100_000, report.Months[0].Received);
        Assert.Equal(lastMonth, report.Months[1].Month);
        Assert.Equal(70_000, report.Months[1].Received);
        Assert.Equal(270_000, report.Months[1].Billed); // 120 000 + 150 000, by the billed month
        Assert.Equal(170_000, report.Months.Sum(month => month.Received));
        Assert.Equal(120_000, report.Expected);
        Assert.Equal(200_000, report.Arrears);

        var row = Assert.Single(report.Debtors);
        Assert.Equal((debtor.CookId, 200_000L, 2, CookStatus.PastDue), (row.CookId, row.Amount, row.Invoices, row.CookStatus));
        Assert.Equal(now.AddDays(-30), row.OldestDueAt, TimeSpan.FromSeconds(1));

        var dashboard = await AdminDashboardEndpoints.BuildAsync(scope.ServiceProvider.GetRequiredService<PlatformStats>(), db, ids, Ct);
        Assert.Equal(dashboard.Kpis.OverdueAmount, report.Arrears);
        Assert.Equal(dashboard.Kpis.OverdueCooks, report.Debtors.Count);
    }

    [Fact]
    public async Task Endpoint_OwnerOnly_ValidatesMonths()
    {
        using var owner = fixture.CreateClient(await AdminTokenAsync(Services, AdminRole.Owner));
        using var ok = await owner.GetAsync("/api/admin/billing/report?months=3", Ct);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var body = await ReadAsync<BillingReportResponse>(ok, Services);
        Assert.Equal(3, body.Months.Count);
        using var defaults = await owner.GetAsync("/api/admin/billing/report", Ct);
        Assert.Equal(12, (await ReadAsync<BillingReportResponse>(defaults, Services)).Months.Count);

        foreach (var months in new[] { "0", "37", "x" })
        {
            using var bad = await owner.GetAsync("/api/admin/billing/report?months=" + months, Ct);
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        }

        using var support = fixture.CreateClient(await AdminTokenAsync(Services, AdminRole.Support));
        using var forbidden = await support.GetAsync("/api/admin/billing/report", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    private Task<int> PaidAtAsync(long invoiceId, DateTimeOffset paidAt) =>
        WithDbAsync(Services, db => db.Invoices.IgnoreQueryFilters([TenantFilter.Name]).Where(row => row.Id == invoiceId)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.PaidAt, paidAt), Ct));
}
