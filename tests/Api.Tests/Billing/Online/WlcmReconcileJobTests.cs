using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Billing;
using Preppa.Api.Billing.Online;
using Preppa.Api.Tests.Seed;
using Preppa.Domain.Cooks;
using Preppa.Domain.Finance;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence.Tenancy;
using static Preppa.Api.Tests.Billing.BillingSeed;
using static Preppa.Api.Tests.Owner.StatsSeed;

namespace Preppa.Api.Tests.Billing.Online;

/// <summary>
/// Step 19c: <c>wlcm-reconcile</c> (every 10 minutes) looks at every open WLCM order: a payment whose webhook never came
/// is written, an order whose invoice was closed by hand is cancelled at WLCM, one WLCM cancelled is closed here, and a
/// <c>creating</c> row a crash left behind becomes <c>unknown</c>. A cancelled (or <c>unknown</c>) order is read again for
/// three days, seldom: it may have been paid with a second attempt. WLCM refusing every call (403, a revoked key) fails
/// the run and tells the owners at most every 6 hours.
/// </summary>
[Collection(BillingCollection.Name)]
public sealed class WlcmReconcileJobTests : IAsyncLifetime
{
    private readonly ApiPostgresFixture fixture;

    public WlcmReconcileJobTests(ApiPostgresFixture fixture)
    {
        this.fixture = fixture;
        fixture.Factory.Wlcm.ClearScripted();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IServiceProvider Services => fixture.Services;

    private FakeWlcmApi Wlcm => fixture.Factory.Wlcm;

    private WlcmReconcileJob Job => Services.GetRequiredService<WlcmReconcileJob>();

    public ValueTask InitializeAsync() => new(ClearThrottleAsync());

    public async ValueTask DisposeAsync() => await ClearThrottleAsync();

    [Fact]
    public async Task Reconcile_MissedWebhook_PaysInvoice()
    {
        var (cook, invoice, order) = await OpenAsync();
        Wlcm.Pay(order.OrderId, "payme", Random.Shared.NextInt64(1_000_000_000, 9_000_000_000));

        Assert.Null(await Job.RunOnceAsync([cook.CookId], [], Ct));

        var stored = await InvoiceAsync(invoice.Id);
        Assert.Equal((InvoiceStatus.Paid, InvoicePaymentMethod.Payme), (stored.Status, stored.Method));
        Assert.Equal(InvoicePaymentOrderStatus.Paid, (await RowAsync(invoice)).Status);
    }

    [Fact]
    public async Task Reconcile_ClosedInvoice_CancelsOpenOrder()
    {
        var (cook, invoice, order) = await OpenAsync();
        var admin = await SilentAdminAsync(Services, AdminRole.Owner);
        await using (var scope = Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<InvoiceActions>().MarkPaidAsync(invoice.Id, InvoicePaymentMethod.Card, admin.UserId, Ct);
        }

        Assert.Null(await Job.RunOnceAsync([cook.CookId], [], Ct));

        Assert.Contains(Wlcm.Requests, request => request.Method == "POST" && request.Path == $"{FakeWlcmApi.OrderPathPrefix}{order.OrderId}/cancel");
        Assert.True(Wlcm.Order(order.OrderId)!.IsCancelled);
        Assert.Equal(InvoicePaymentOrderStatus.Cancelled, (await RowAsync(invoice)).Status);
        Assert.Equal(InvoicePaymentMethod.Card, (await InvoiceAsync(invoice.Id)).Method);
    }

    [Fact]
    public async Task Reconcile_CancelReturnsFalse_KeepsOpen()
    {
        var (cook, invoice, order) = await OpenAsync();
        await WithDbAsync(Services, db => db.Invoices.IgnoreQueryFilters([TenantFilter.Name]).Where(entry => entry.Id == invoice.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(entry => entry.Status, InvoiceStatus.Cancelled), Ct));
        Wlcm.Order(order.OrderId)!.CancelAnswer = false;

        Assert.Null(await Job.RunOnceAsync([cook.CookId], [], Ct));

        Assert.Equal(InvoicePaymentOrderStatus.Open, (await RowAsync(invoice)).Status);
        Assert.Equal(2, Wlcm.Requests.Count(request => request.Path == $"{FakeWlcmApi.OrderPathPrefix}{order.OrderId}/status"));
    }

    [Fact]
    public async Task Reconcile_CancelledInWlcm_MarksCancelled()
    {
        var (cook, invoice, order) = await OpenAsync();
        Wlcm.CancelInWlcm(order.OrderId);

        Assert.Null(await Job.RunOnceAsync([cook.CookId], [], Ct));

        Assert.Equal(InvoicePaymentOrderStatus.Cancelled, (await RowAsync(invoice)).Status);
        Assert.Equal(InvoiceStatus.Pending, (await InvoiceAsync(invoice.Id)).Status);
    }

    [Fact]
    public async Task Reconcile_OrderUnknownToWlcm_BecomesUnknown_IsNoProblem()
    {
        // 404 is an answer, not an outage: the row stops blocking the invoice's next order and no owner is alerted.
        var (cook, invoice, order) = await OpenAsync();
        Wlcm.Forget(order.OrderId);

        Assert.Null(await Job.RunOnceAsync([cook.CookId], [], Ct));

        var row = await RowAsync(invoice);
        Assert.Equal((InvoicePaymentOrderStatus.Unknown, order.OrderId), (row.Status, row.WlcmOrderId));
        Assert.Equal(InvoiceStatus.Pending, (await InvoiceAsync(invoice.Id)).Status);
    }

    [Theory]
    [InlineData(InvoicePaymentOrderStatus.Cancelled, 25)]
    [InlineData(InvoicePaymentOrderStatus.Cancelled, (2 * 24 * 60) + 5)]
    [InlineData(InvoicePaymentOrderStatus.Unknown, 65)]
    public async Task Reconcile_ClosedOrderPaidWithASecondAttempt_PaysInvoice(InvoicePaymentOrderStatus status, int minutesAgo)
    {
        // The first attempt was cancelled (or WLCM answered 404 for a while), the cook tried again on the same page and
        // paid, and the webhook of that payment was lost.
        var (cook, invoice, order) = await OpenAsync();
        await CloseRowAsync(invoice, status, TimeSpan.FromMinutes(minutesAgo));
        Wlcm.Pay(order.OrderId, "click", Random.Shared.NextInt64(1_000_000_000, 9_000_000_000));

        Assert.Null(await Job.RunOnceAsync([cook.CookId], [], Ct));

        var stored = await InvoiceAsync(invoice.Id);
        Assert.Equal((InvoiceStatus.Paid, InvoicePaymentMethod.Click), (stored.Status, stored.Method));
        Assert.Equal(InvoicePaymentOrderStatus.Paid, (await RowAsync(invoice)).Status);
    }

    [Theory]
    [InlineData(InvoicePaymentOrderStatus.Cancelled, 90)]
    [InlineData(InvoicePaymentOrderStatus.Cancelled, (3 * 24 * 60) + 1)]
    [InlineData(InvoicePaymentOrderStatus.Unknown, (3 * 24 * 60) + 1)]
    public async Task Reconcile_ClosedOrder_BetweenReadsOrTooOld_IsNotRead(InvoicePaymentOrderStatus status, int minutesAgo)
    {
        var (cook, invoice, order) = await OpenAsync();
        await CloseRowAsync(invoice, status, TimeSpan.FromMinutes(minutesAgo));

        Assert.Null(await Job.RunOnceAsync([cook.CookId], [], Ct));

        Assert.DoesNotContain(Wlcm.Requests, request => request.Path == $"{FakeWlcmApi.OrderPathPrefix}{order.OrderId}/status");
        Assert.Equal(status, (await RowAsync(invoice)).Status);
    }

    [Fact]
    public async Task Reconcile_CancelledOrder_StillCancelled_StaysAsItIs()
    {
        var (cook, invoice, order) = await OpenAsync();
        Wlcm.CancelInWlcm(order.OrderId);
        await CloseRowAsync(invoice, InvoicePaymentOrderStatus.Cancelled, TimeSpan.FromMinutes(65));
        var before = await RowAsync(invoice);

        Assert.Null(await Job.RunOnceAsync([cook.CookId], [], Ct));

        Assert.Single(Wlcm.Requests, request => request.Path == $"{FakeWlcmApi.OrderPathPrefix}{order.OrderId}/status");
        var after = await RowAsync(invoice);

        // The time of the cancel stays: the three days are counted from it.
        Assert.Equal((InvoicePaymentOrderStatus.Cancelled, before.UpdatedAt), (after.Status, after.UpdatedAt));
        Assert.Equal(InvoiceStatus.Pending, (await InvoiceAsync(invoice.Id)).Status);
    }

    [Fact]
    public void Reread_InThreeDays_CostsFewCalls()
    {
        // A run every ten minutes, the first one three minutes after the cancel: each in the first hour, then one an hour.
        var reads = Enumerable.Range(0, 5 * 24 * 6)
            .Select(run => TimeSpan.FromMinutes((run * 10) + 3))
            .Where(WlcmReconcileJob.IsRereadDue)
            .ToList();

        Assert.Equal(6 + 71, reads.Count);
        Assert.True(reads[^1] < TimeSpan.FromDays(3));
    }

    [Fact]
    public async Task Reconcile_StaleCreating_BecomesUnknown()
    {
        var (cook, invoice) = await SeedAsync();
        var (stale, fresh) = await WithDbAsync(Services, async db =>
        {
            var old = new InvoicePaymentOrder
            {
                CookId = invoice.CookId, InvoiceId = invoice.Id, Attempt = 0, ExternalId = $"test-inv-{invoice.Id}", Amount = invoice.Amount,
                Status = InvoicePaymentOrderStatus.Creating, CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-3), UpdatedAt = DateTimeOffset.UtcNow.AddMinutes(-3),
            };
            db.InvoicePaymentOrders.Add(old);
            await db.SaveChangesAsync(Ct);
            var other = await BillingSeed.InvoiceAsync(Services, cook.CookId, new DateOnly(2026, 10, 1), DateTimeOffset.UtcNow.AddDays(3));
            var young = new InvoicePaymentOrder
            {
                CookId = other.CookId, InvoiceId = other.Id, Attempt = 0, ExternalId = $"test-inv-{other.Id}", Amount = other.Amount,
                Status = InvoicePaymentOrderStatus.Creating, UpdatedAt = DateTimeOffset.UtcNow,
            };
            db.InvoicePaymentOrders.Add(young);
            await db.SaveChangesAsync(Ct);
            return (old.Id, young.Id);
        });

        Assert.Null(await Job.RunOnceAsync([cook.CookId], [], Ct));

        Assert.Equal(InvoicePaymentOrderStatus.Unknown, (await RowByIdAsync(stale)).Status);
        Assert.Equal(InvoicePaymentOrderStatus.Creating, (await RowByIdAsync(fresh)).Status);
    }

    [Fact]
    public async Task Reconcile_Forbidden_ReturnsProblem_AlertsOnce()
    {
        var owner = await ApiSeed.SeedAdminAsync(Services, AdminRole.Owner);
        try
        {
            var (cook, invoice, _) = await OpenAsync();
            Wlcm.FailNext(FakeWlcmApi.OrderPathPrefix, HttpStatusCode.Forbidden, """{"error":"ip_not_allowed"}""");
            Wlcm.FailNext(FakeWlcmApi.OrderPathPrefix, HttpStatusCode.Forbidden, """{"error":"ip_not_allowed"}""");

            var first = await Job.RunOnceAsync([cook.CookId], [owner.TelegramId], Ct);
            var second = await Job.RunOnceAsync([cook.CookId], [owner.TelegramId], Ct);

            Assert.NotNull(first);
            Assert.Contains("403", first, StringComparison.Ordinal);
            Assert.DoesNotContain("test-key", first, StringComparison.Ordinal);
            Assert.NotNull(second);
            var alert = Assert.Single(await TextsAsync(owner.TelegramId), text => text.Contains("WLCM bilan ishlab bo'lmayapti", StringComparison.Ordinal));
            Assert.Contains(first, alert, StringComparison.Ordinal);
            Assert.Equal(InvoicePaymentOrderStatus.Open, (await RowAsync(invoice)).Status);
        }
        finally
        {
            await WithDbAsync(Services, db => db.AdminUsers.Where(row => row.UserId == owner.UserId).ExecuteDeleteAsync(CancellationToken.None));
        }
    }

    [Fact]
    public async Task Reconcile_NoOpenOrders_WlcmRefuses_AlertsOwners()
    {
        // A production server whose IP WLCM has not whitelisted refuses every create: the rows end failed, none stays open,
        // so the run asks WLCM who we are and still tells the owners.
        var owner = await ApiSeed.SeedAdminAsync(Services, AdminRole.Owner);
        try
        {
            var cook = await CookAsync(Services, CookStatus.Active, lastActiveAt: DateTimeOffset.UtcNow);
            Wlcm.FailNext(FakeWlcmApi.PartnerPath, HttpStatusCode.Forbidden, """{"error":"ip_not_allowed"}""");

            var problem = await Job.RunOnceAsync([cook.CookId], [owner.TelegramId], Ct);

            Assert.NotNull(problem);
            Assert.Contains("403", problem, StringComparison.Ordinal);
            var alert = Assert.Single(await TextsAsync(owner.TelegramId), text => text.Contains("WLCM bilan ishlab bo'lmayapti", StringComparison.Ordinal));
            Assert.Contains(problem, alert, StringComparison.Ordinal);
        }
        finally
        {
            await WithDbAsync(Services, db => db.AdminUsers.Where(row => row.UserId == owner.UserId).ExecuteDeleteAsync(CancellationToken.None));
        }
    }

    [Fact]
    public async Task Reconcile_NoOpenOrders_WlcmAnswers_IsQuiet()
    {
        var cook = await CookAsync(Services, CookStatus.Active, lastActiveAt: DateTimeOffset.UtcNow);

        Assert.Null(await Job.RunOnceAsync([cook.CookId], [], Ct));
        Assert.Contains(Wlcm.Requests, request => request is { Method: "GET", Path: FakeWlcmApi.PartnerPath });
    }

    [Fact]
    public async Task Reconcile_Disabled_DoesNothing()
    {
        var (cook, _, _) = await OpenAsync();
        await using var factory = new ApiFactory(
            fixture.ConnectionString,
            new Dictionary<string, string?> { ["Wlcm:ApiKey"] = "", ["Wlcm:ApiSecret"] = "", ["Wlcm:WebhookSecret"] = "" });

        Assert.Null(await factory.Services.GetRequiredService<WlcmReconcileJob>().RunOnceAsync([cook.CookId], [], Ct));

        Assert.Empty(factory.Wlcm.Requests);
    }

    private async Task<(SeededCook Cook, Invoice Invoice)> SeedAsync()
    {
        await CardAsync(Services);
        var cook = await CookAsync(Services, CookStatus.Active, lastActiveAt: DateTimeOffset.UtcNow, name: "Reconcile " + Guid.NewGuid().ToString("N")[..8]);
        var invoice = await BillingSeed.InvoiceAsync(Services, cook.CookId, new DateOnly(2026, 11, 1), DateTimeOffset.UtcNow.AddDays(3), amount: 150_000);
        return (cook, invoice);
    }

    /// <summary>A pending invoice with its WLCM order opened through a pay tap.</summary>
    private async Task<(SeededCook Cook, Invoice Invoice, FakeWlcmApi.FakeOrder Order)> OpenAsync()
    {
        var (cook, invoice) = await SeedAsync();
        using var client = fixture.Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var tap = await client.GetAsync($"/pay/{Services.GetRequiredService<InvoicePayRefs>().Create(invoice.Id)}/click", Ct);
        Assert.Equal(HttpStatusCode.Redirect, tap.StatusCode);
        var order = Assert.Single(Wlcm.OrdersWithExternalPrefix($"test-inv-{invoice.Id}"), entry => entry.ExternalId == $"test-inv-{invoice.Id}");
        return (cook, invoice, order);
    }

    /// <summary>The invoice's order row left the live ones (cancelled, or 404 at WLCM) <paramref name="ago"/>.</summary>
    private Task CloseRowAsync(Invoice invoice, InvoicePaymentOrderStatus status, TimeSpan ago)
    {
        var at = DateTimeOffset.UtcNow - ago;
        return WithDbAsync(Services, db => db.InvoicePaymentOrders.IgnoreQueryFilters([TenantFilter.Name])
            .Where(row => row.InvoiceId == invoice.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.Status, status).SetProperty(row => row.UpdatedAt, at), Ct));
    }

    private Task<Invoice> InvoiceAsync(long id) =>
        WithDbAsync(Services, db => db.Invoices.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking().SingleAsync(entry => entry.Id == id, Ct));

    private Task<InvoicePaymentOrder> RowAsync(Invoice invoice) =>
        WithDbAsync(Services, db => db.InvoicePaymentOrders.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .SingleAsync(row => row.InvoiceId == invoice.Id, Ct));

    private Task<InvoicePaymentOrder> RowByIdAsync(long id) =>
        WithDbAsync(Services, db => db.InvoicePaymentOrders.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking().SingleAsync(row => row.Id == id, Ct));

    private async Task<List<string>> TextsAsync(long chatId)
    {
        var payloads = await WithDbAsync(Services, db => db.OutboxMessages
            .Where(message => message.ChatId == chatId && message.Payload != null)
            .OrderBy(message => message.Id).Select(message => message.Payload!).ToListAsync(Ct));
        return [.. payloads.Select(payload => JsonNode.Parse(payload)?["text"]?.GetValue<string>()).OfType<string>()];
    }

    private Task ClearThrottleAsync() =>
        WithDbAsync(Services, db => db.Database.ExecuteSqlAsync($"DELETE FROM alert_throttles WHERE key = {WlcmReconcileJob.ThrottleKey}", CancellationToken.None));
}
