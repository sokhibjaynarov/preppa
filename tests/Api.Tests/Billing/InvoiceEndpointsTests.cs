using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Tests.Seed;
using Preppa.Domain.Cooks;
using Preppa.Domain.Finance;
using Preppa.Domain.Platform;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence.Tenancy;
using static Preppa.Api.Tests.Billing.BillingSeed;
using Stats = Preppa.Api.Tests.Owner.StatsSeed;

namespace Preppa.Api.Tests.Billing;

/// <summary>
/// The owner's invoices (SPEC "Super-admin panel" 5; plan decisions 6, 11, 12): the list with filters and the overdue
/// mark, "to'landi" (full amount only; trial → active, past_due → active once nothing is overdue; the cook hears),
/// cancelling a wrong pending invoice, and the reminder (one per invoice and day). Support sees none of it.
/// </summary>
[Collection(BillingCollection.Name)]
public sealed class InvoiceEndpointsTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    private async Task<HttpClient> AdminAsync(AdminRole role) => fixture.CreateClient(await Stats.AdminTokenAsync(Services, role));

    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    private sealed record Item(
        long Id, long CookId, string CookName, DateOnly PeriodStart, DateOnly PeriodEnd, long Amount, long MonthlyPrice, long PerOrderPrice,
        long OrderCount, string Status, bool Overdue, DateTimeOffset DueAt, DateTimeOffset? PaidAt, string? Method);

    private sealed record ListPage(List<Item> Items, int Total, int Page, int PageSize);

    private sealed record Paid(long Id, string Status, string CookStatus);

    [Fact]
    public async Task List_FiltersByCookStatusAndPeriod_OverdueFirst()
    {
        var cook = await CookAsync(Services, CookStatus.PastDue, name: "Ro'yxat oshpazi");
        var overdue = await InvoiceAsync(Services, cook.CookId, new DateOnly(2026, 9, 1), Now.AddDays(-20), amount: 100_000);
        var pending = await InvoiceAsync(Services, cook.CookId, new DateOnly(2026, 11, 1), Now.AddDays(3), amount: 120_000);
        var paid = await InvoiceAsync(Services, cook.CookId, new DateOnly(2026, 10, 1), Now.AddDays(-50), amount: 110_000, status: InvoiceStatus.Paid);
        using var owner = await AdminAsync(AdminRole.Owner);

        var all = await owner.GetFromJsonAsync<ListPage>($"/api/admin/invoices?cookId={cook.CookId}", Customers.CustomerApi.Json(Services), Ct);
        Assert.Equal([overdue.Id, pending.Id, paid.Id], all!.Items.Select(item => item.Id));
        Assert.Equal(3, all.Total);
        Assert.Equal([true, false, false], all.Items.Select(item => item.Overdue));
        Assert.Equal("Ro'yxat oshpazi", all.Items[0].CookName);
        Assert.Equal(("paid", "card"), (all.Items[2].Status, all.Items[2].Method));

        var onlyOverdue = await owner.GetFromJsonAsync<ListPage>($"/api/admin/invoices?cookId={cook.CookId}&status=overdue", Customers.CustomerApi.Json(Services), Ct);
        Assert.Equal([overdue.Id], onlyOverdue!.Items.Select(item => item.Id));
        var onlyPending = await owner.GetFromJsonAsync<ListPage>($"/api/admin/invoices?cookId={cook.CookId}&status=pending", Customers.CustomerApi.Json(Services), Ct);
        Assert.Equal([overdue.Id, pending.Id], onlyPending!.Items.Select(item => item.Id));
        var october = await owner.GetFromJsonAsync<ListPage>($"/api/admin/invoices?cookId={cook.CookId}&period=2026-10", Customers.CustomerApi.Json(Services), Ct);
        Assert.Equal([paid.Id], october!.Items.Select(item => item.Id));

        using var bad = await owner.GetAsync("/api/admin/invoices?status=lost", Ct);
        using var badPeriod = await owner.GetAsync("/api/admin/invoices?period=2026-13", Ct);
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, badPeriod.StatusCode);
    }

    [Fact]
    public async Task Support_CannotListCancelOrRemind()
    {
        var cook = await CookAsync(Services);
        var invoice = await InvoiceAsync(Services, cook.CookId, new DateOnly(2026, 11, 1), Now.AddDays(3));
        using var support = await AdminAsync(AdminRole.Support);

        Assert.Equal(HttpStatusCode.Forbidden, (await support.GetAsync("/api/admin/invoices", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await support.PostAsJsonAsync($"/api/admin/invoices/{invoice.Id}/cancel", new { reason = "x" }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await support.PostAsJsonAsync($"/api/admin/invoices/{invoice.Id}/remind", new { }, Ct)).StatusCode);
        Assert.Equal(InvoiceStatus.Pending, Assert.Single(await InvoicesAsync(Services, cook.CookId)).Status);
    }

    [Fact]
    public async Task MarkPaid_TrialBecomesActive_CookHears_NoLedgerTouched_AmountIgnored()
    {
        var cook = await CookAsync(Services, CookStatus.Trial);
        var invoice = await InvoiceAsync(Services, cook.CookId, new DateOnly(2026, 11, 1), Now.AddDays(3), amount: 153_000);
        using var owner = await AdminAsync(AdminRole.Owner);

        using var response = await owner.PostAsJsonAsync($"/api/admin/invoices/{invoice.Id}/mark-paid", new { method = "card", amount = 1 }, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new Paid(invoice.Id, "paid", "active"), await ReadAsync<Paid>(response, Services));
        var saved = Assert.Single(await InvoicesAsync(Services, cook.CookId));
        Assert.Equal((153_000L, InvoiceStatus.Paid, InvoicePaymentMethod.Card), (saved.Amount, saved.Status, saved.Method!.Value));
        Assert.Equal(CookStatus.Active, (await LoadCookAsync(Services, cook.CookId)).Status);
        Assert.Equal("Preppa: 01.11.2026 – 30.11.2026 uchun 153 000 so'm to'lovingiz qabul qilindi. Rahmat!", Assert.Single(await PlatformMessagesAsync(fixture, cook.OwnerTelegramId)));
        Assert.Equal(0, await Stats.WithDbAsync(Services, db => db.LedgerEntries.IgnoreQueryFilters([TenantFilter.Name]).CountAsync(entry => entry.CookId == cook.CookId, Ct)));
        var statusAudit = await Stats.WithDbAsync(Services, db => db.AuditLog.IgnoreQueryFilters([TenantFilter.Name])
            .SingleAsync(entry => entry.CookId == cook.CookId && entry.Action == "cook.status_auto", Ct));
        Assert.Contains("trial", statusAudit.Before);
        Assert.Contains("active", statusAudit.After);
    }

    [Fact]
    public async Task MarkPaid_PastDueBackToActive_OnlyWhenNothingElseIsOverdue()
    {
        var cook = await CookAsync(Services, CookStatus.PastDue);
        var older = await InvoiceAsync(Services, cook.CookId, new DateOnly(2026, 9, 1), Now.AddDays(-40));
        var newer = await InvoiceAsync(Services, cook.CookId, new DateOnly(2026, 10, 1), Now.AddDays(-10));
        var future = await InvoiceAsync(Services, cook.CookId, new DateOnly(2026, 11, 1), Now.AddDays(5));
        using var owner = await AdminAsync(AdminRole.Owner);

        using var first = await owner.PostAsJsonAsync($"/api/admin/invoices/{older.Id}/mark-paid", new { method = "cash" }, Ct);
        Assert.Equal("past_due", (await ReadAsync<Paid>(first, Services)).CookStatus);

        using var second = await owner.PostAsJsonAsync($"/api/admin/invoices/{newer.Id}/mark-paid", new { method = "cash" }, Ct);
        Assert.Equal("active", (await ReadAsync<Paid>(second, Services)).CookStatus);
        Assert.Equal(CookStatus.Active, (await LoadCookAsync(Services, cook.CookId)).Status);
        Assert.Equal(InvoiceStatus.Pending, (await InvoicesAsync(Services, cook.CookId)).Single(invoice => invoice.Id == future.Id).Status);
    }

    [Theory]
    [InlineData(CookStatus.Suspended)]
    [InlineData(CookStatus.Churned)]
    [InlineData(CookStatus.Active)]
    public async Task MarkPaid_OtherStatusesStay(CookStatus status)
    {
        var cook = await CookAsync(Services, status);
        var invoice = await InvoiceAsync(Services, cook.CookId, new DateOnly(2026, 11, 1), Now.AddDays(-30));
        using var owner = await AdminAsync(AdminRole.Owner);

        using var response = await owner.PostAsJsonAsync($"/api/admin/invoices/{invoice.Id}/mark-paid", new { method = "payme" }, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(status, (await LoadCookAsync(Services, cook.CookId)).Status);
    }

    [Fact]
    public async Task Cancel_PendingOnly_WithReason_RecoversPastDue()
    {
        var cook = await CookAsync(Services, CookStatus.PastDue);
        var wrong = await InvoiceAsync(Services, cook.CookId, new DateOnly(2026, 10, 1), Now.AddDays(-20));
        var paid = await InvoiceAsync(Services, cook.CookId, new DateOnly(2026, 9, 1), Now.AddDays(-50), status: InvoiceStatus.Paid);
        using var owner = await AdminAsync(AdminRole.Owner);

        using var noReason = await owner.PostAsJsonAsync($"/api/admin/invoices/{wrong.Id}/cancel", new { reason = " " }, Ct);
        using var cancel = await owner.PostAsJsonAsync($"/api/admin/invoices/{wrong.Id}/cancel", new { reason = "Tarif xato edi" }, Ct);
        using var again = await owner.PostAsJsonAsync($"/api/admin/invoices/{wrong.Id}/cancel", new { reason = "Tarif xato edi" }, Ct);
        using var paidCancel = await owner.PostAsJsonAsync($"/api/admin/invoices/{paid.Id}/cancel", new { reason = "x" }, Ct);
        using var payCancelled = await owner.PostAsJsonAsync($"/api/admin/invoices/{wrong.Id}/mark-paid", new { method = "cash" }, Ct);
        using var unknown = await owner.PostAsJsonAsync("/api/admin/invoices/999999999/cancel", new { reason = "x" }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, paidCancel.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, payCancelled.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        var saved = (await InvoicesAsync(Services, cook.CookId)).Single(invoice => invoice.Id == wrong.Id);
        Assert.Equal((InvoiceStatus.Cancelled, (DateTimeOffset?)null, (InvoicePaymentMethod?)null), (saved.Status, saved.PaidAt, saved.Method));
        Assert.Equal(CookStatus.Active, (await LoadCookAsync(Services, cook.CookId)).Status);
        var audit = await Stats.WithDbAsync(Services, db => db.AuditLog.IgnoreQueryFilters([TenantFilter.Name])
            .SingleAsync(entry => entry.Entity == "invoice" && entry.EntityId == wrong.Id.ToString() && entry.Action == "invoice.cancel", Ct));
        Assert.Contains("Tarif xato edi", audit.After);
        Assert.Equal(AuditActorType.Owner, audit.ActorType);
    }

    [Fact]
    public async Task Remind_OncePerInvoiceAndDay_PendingOnly()
    {
        await CardAsync(Services);
        var cook = await CookAsync(Services);
        var invoice = await InvoiceAsync(Services, cook.CookId, new DateOnly(2026, 11, 1), new DateTimeOffset(2026, 12, 8, 0, 0, 0, TimeSpan.Zero), amount: 99_000);
        var paid = await InvoiceAsync(Services, cook.CookId, new DateOnly(2026, 10, 1), Now.AddDays(-5), status: InvoiceStatus.Paid);
        using var owner = await AdminAsync(AdminRole.Owner);

        using var first = await owner.PostAsJsonAsync($"/api/admin/invoices/{invoice.Id}/remind", new { }, Ct);
        using var second = await owner.PostAsJsonAsync($"/api/admin/invoices/{invoice.Id}/remind", new { }, Ct);
        using var ofPaid = await owner.PostAsJsonAsync($"/api/admin/invoices/{paid.Id}/remind", new { }, Ct);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, ofPaid.StatusCode);
        Assert.Equal(
            "Preppa: eslatma. 01.11.2026 – 30.11.2026 uchun 99 000 so'm to'lov kutilmoqda. Muddat: 08.12.2026.\n\nTo'lov uchun karta: " + Card + " (Preppa)" + AppsLine,
            Assert.Single(await PlatformMessagesAsync(fixture, cook.OwnerTelegramId)));
        Assert.Equal(1, await Stats.WithDbAsync(Services, db => db.AuditLog.IgnoreQueryFilters([TenantFilter.Name])
            .CountAsync(entry => entry.EntityId == invoice.Id.ToString() && entry.Action == "invoice.remind", Ct)));
    }

    [Fact]
    public async Task Remind_ParallelClicks_OneMessage()
    {
        await CardAsync(Services);
        var cook = await CookAsync(Services);
        var invoice = await InvoiceAsync(Services, cook.CookId, new DateOnly(2026, 11, 1), Now.AddDays(3));
        var token = await Stats.AdminTokenAsync(Services, AdminRole.Owner);

        var codes = await Task.WhenAll(Enumerable.Range(0, 6).Select(async _ =>
        {
            using var client = fixture.CreateClient(token);
            return (await client.PostAsJsonAsync($"/api/admin/invoices/{invoice.Id}/remind", new { }, Ct)).StatusCode;
        }));

        Assert.Equal(1, codes.Count(code => code == HttpStatusCode.OK));
        Assert.Equal(5, codes.Count(code => code == HttpStatusCode.Conflict));
        Assert.Single(await PlatformMessagesAsync(fixture, cook.OwnerTelegramId));
    }
}
