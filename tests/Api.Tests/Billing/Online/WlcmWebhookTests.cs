using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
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
/// Step 19c: WLCM's payment webhook. The package checks the signature; the handler re-reads the order's status and
/// writes it through <see cref="OnlinePayments"/>, so a forged, repeated, unpaid or foreign event changes nothing, and a
/// failing status read answers 500 (WLCM retries; the reconcile job also catches it).
/// </summary>
[Collection(BillingCollection.Name)]
public sealed class WlcmWebhookTests
{
    private readonly ApiPostgresFixture fixture;

    public WlcmWebhookTests(ApiPostgresFixture fixture)
    {
        this.fixture = fixture;
        fixture.Factory.Wlcm.ClearScripted();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IServiceProvider Services => fixture.Services;

    private FakeWlcmApi Wlcm => fixture.Factory.Wlcm;

    [Fact]
    public async Task Webhook_Paid_ClosesInvoice()
    {
        var (cook, invoice, order) = await OpenAsync();
        var paymentId = NextPaymentId();
        Wlcm.Pay(order.OrderId, "click", paymentId);

        using var response = await PostAsync(WlcmWebhookSigner.PaymentBody(order.OrderId, paymentId, 2, order.ExternalId, invoice.Amount));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var stored = await InvoiceAsync(invoice.Id);
        Assert.Equal((InvoiceStatus.Paid, InvoicePaymentMethod.Click), (stored.Status, stored.Method));
        Assert.Contains("to'lovingiz qabul qilindi", Assert.Single(await PaidMessagesAsync(cook)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Webhook_Repeated_ChangesNothing()
    {
        var (cook, invoice, order) = await OpenAsync();
        var paymentId = NextPaymentId();
        Wlcm.Pay(order.OrderId, "click", paymentId);
        var body = WlcmWebhookSigner.PaymentBody(order.OrderId, paymentId, 2, order.ExternalId, invoice.Amount);

        using var first = await PostAsync(body);
        using var second = await PostAsync(body);

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (first.StatusCode, second.StatusCode));
        Assert.Single(await PaidMessagesAsync(cook));
        Assert.Single(await AuditAsync(invoice.Id));
    }

    [Fact]
    public async Task Webhook_BadSignature_401()
    {
        var (_, invoice, order) = await OpenAsync();
        var paymentId = NextPaymentId();
        Wlcm.Pay(order.OrderId, "click", paymentId);
        var before = StatusCalls(order.OrderId);

        using var response = await PostAsync(WlcmWebhookSigner.PaymentBody(order.OrderId, paymentId, 2, secret: "not-the-secret"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(InvoiceStatus.Pending, (await InvoiceAsync(invoice.Id)).Status);
        Assert.Equal(before, StatusCalls(order.OrderId));
    }

    [Fact]
    public async Task Webhook_StatusNotPaid_KeepsPending()
    {
        var (_, invoice, order) = await OpenAsync();

        using var response = await PostAsync(WlcmWebhookSigner.PaymentBody(order.OrderId, NextPaymentId(), 2, order.ExternalId, invoice.Amount));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(InvoiceStatus.Pending, (await InvoiceAsync(invoice.Id)).Status);
        Assert.Equal(1, StatusCalls(order.OrderId));
    }

    [Fact]
    public async Task Webhook_SecondPaymentId_AlertsOwners()
    {
        var owner = await ApiSeed.SeedAdminAsync(Services, AdminRole.Owner);
        var (cook, invoice, order) = await OpenAsync();
        var firstPayment = NextPaymentId();
        Wlcm.Pay(order.OrderId, "click", firstPayment);
        (await PostAsync(WlcmWebhookSigner.PaymentBody(order.OrderId, firstPayment, 2))).Dispose();
        var secondPayment = NextPaymentId();
        Wlcm.Pay(order.OrderId, "payme", secondPayment);

        using var response = await PostAsync(WlcmWebhookSigner.PaymentBody(order.OrderId, secondPayment, 2, provider: "payme"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal((InvoiceStatus.Paid, InvoicePaymentMethod.Click), ((await InvoiceAsync(invoice.Id)).Status, (await InvoiceAsync(invoice.Id)).Method));
        var name = (await LoadCookAsync(Services, cook.CookId)).DisplayName;
        var alert = Assert.Single(await TextsAsync(owner.TelegramId), text => text.Contains(name, StringComparison.Ordinal));
        Assert.Contains("ikkinchi to'lov", alert, StringComparison.Ordinal);
        Assert.Contains("Payme orqali", alert, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Webhook_SecondPaymentId_StatusStillShowsFirst_AlertsOwners()
    {
        // Whether WLCM refuses a second payment, and what its status then shows, is unverified (design §13): the signed
        // webhook's payment_id decides, even when the status endpoint still reports the first payment.
        var owner = await ApiSeed.SeedAdminAsync(Services, AdminRole.Owner);
        var (cook, invoice, order) = await OpenAsync();
        var firstPayment = NextPaymentId();
        Wlcm.Pay(order.OrderId, "click", firstPayment);
        (await PostAsync(WlcmWebhookSigner.PaymentBody(order.OrderId, firstPayment, 2))).Dispose();

        using var response = await PostAsync(WlcmWebhookSigner.PaymentBody(order.OrderId, NextPaymentId(), 2, provider: "payme"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(InvoiceStatus.Paid, (await InvoiceAsync(invoice.Id)).Status);
        var name = (await LoadCookAsync(Services, cook.CookId)).DisplayName;
        var alert = Assert.Single(await TextsAsync(owner.TelegramId), text => text.Contains(name, StringComparison.Ordinal));
        Assert.Contains("ikkinchi to'lov", alert, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Webhook_DroppedAttemptCancelledAfterAnotherPaid_NoAlert()
    {
        // The cook drops the first attempt in the app and pays the second one. WLCM then reports the first attempt's
        // cancel, with that attempt's payment id: it is not a second payment.
        var owner = await ApiSeed.SeedAdminAsync(Services, AdminRole.Owner);
        var (cook, invoice, order) = await OpenAsync();
        var (dropped, paid) = (NextPaymentId(), NextPaymentId());
        Wlcm.Pay(order.OrderId, "payme", paid);
        (await PostAsync(WlcmWebhookSigner.PaymentBody(order.OrderId, paid, 2, provider: "payme"))).Dispose();

        using var response = await PostAsync(WlcmWebhookSigner.PaymentBody(order.OrderId, dropped, -2));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal((InvoiceStatus.Paid, InvoicePaymentMethod.Payme), ((await InvoiceAsync(invoice.Id)).Status, (await InvoiceAsync(invoice.Id)).Method));
        Assert.Equal((InvoicePaymentOrderStatus.Paid, paid), await RowAsync(order.OrderId));
        Assert.Empty(await OwnerTextsAsync(owner, cook));
    }

    [Fact]
    public async Task Webhook_DroppedAttemptCancelledBeforeThePaidEvent_WritesTheRealPayment()
    {
        // The same two attempts, the cancel's delivery comes first: the status already says paid, so the invoice closes
        // with the payment the status names, and the paid event that follows is a duplicate, not a second payment.
        var owner = await ApiSeed.SeedAdminAsync(Services, AdminRole.Owner);
        var (cook, invoice, order) = await OpenAsync();
        var (dropped, paid) = (NextPaymentId(), NextPaymentId());
        Wlcm.Pay(order.OrderId, "payme", paid);

        (await PostAsync(WlcmWebhookSigner.PaymentBody(order.OrderId, dropped, -2))).Dispose();
        Assert.Equal((InvoicePaymentOrderStatus.Paid, paid), await RowAsync(order.OrderId));
        using var response = await PostAsync(WlcmWebhookSigner.PaymentBody(order.OrderId, paid, 2, provider: "payme"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(InvoiceStatus.Paid, (await InvoiceAsync(invoice.Id)).Status);
        Assert.Single(await PaidMessagesAsync(cook));
        Assert.Empty(await OwnerTextsAsync(owner, cook));
    }

    [Fact]
    public async Task Webhook_StatusCallFails_500_NoChange()
    {
        var (_, invoice, order) = await OpenAsync();
        var paymentId = NextPaymentId();
        Wlcm.Pay(order.OrderId, "click", paymentId);
        Wlcm.FailNext(FakeWlcmApi.OrderPathPrefix, HttpStatusCode.InternalServerError);

        using var response = await PostAsync(WlcmWebhookSigner.PaymentBody(order.OrderId, paymentId, 2));

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(InvoiceStatus.Pending, (await InvoiceAsync(invoice.Id)).Status);
    }

    [Fact]
    public async Task Webhook_UnknownOrderOurPrefix_AlertsOwners()
    {
        var owner = await ApiSeed.SeedAdminAsync(Services, AdminRole.Owner);
        var externalId = $"test-inv-{Random.Shared.NextInt64(10_000_000, 99_999_999)}";
        var orderId = Wlcm.AddOrder(externalId, 77_000);
        var paymentId = NextPaymentId();
        Wlcm.Pay(orderId, "click", paymentId);
        var body = WlcmWebhookSigner.PaymentBody(orderId, paymentId, 2, externalId, 77_000);

        using var response = await PostAsync(body);
        (await PostAsync(body)).Dispose();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var alert = Assert.Single(await TextsAsync(owner.TelegramId), text => text.Contains(externalId, StringComparison.Ordinal));
        Assert.Contains("bazada topilmadi", alert, StringComparison.Ordinal);
        Assert.Contains("77 000 so'm", alert, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Webhook_UnknownOrderOtherPrefix_Ignored()
    {
        var owner = await ApiSeed.SeedAdminAsync(Services, AdminRole.Owner);
        var externalId = $"stg-inv-{Random.Shared.NextInt64(10_000_000, 99_999_999)}";
        var orderId = Wlcm.AddOrder(externalId, 77_000);
        var paymentId = NextPaymentId();
        Wlcm.Pay(orderId, "click", paymentId);

        using var response = await PostAsync(WlcmWebhookSigner.PaymentBody(orderId, paymentId, 2, externalId, 77_000));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain(await TextsAsync(owner.TelegramId), text => text.Contains(externalId, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Webhook_Pending_Ignored()
    {
        var (_, invoice, order) = await OpenAsync();

        using var response = await PostAsync(WlcmWebhookSigner.PaymentBody(order.OrderId, null, 1));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, StatusCalls(order.OrderId));
        Assert.Equal(InvoiceStatus.Pending, (await InvoiceAsync(invoice.Id)).Status);
    }

    [Fact]
    public async Task Webhook_NotMappedWhenDisabled()
    {
        var (_, invoice, order) = await OpenAsync();
        var paymentId = NextPaymentId();
        Wlcm.Pay(order.OrderId, "click", paymentId);
        await using var factory = new ApiFactory(
            fixture.ConnectionString,
            new Dictionary<string, string?> { ["Wlcm:ApiKey"] = "", ["Wlcm:ApiSecret"] = "", ["Wlcm:WebhookSecret"] = "" });
        using var client = factory.CreateClient();

        using var response = await client.PostAsync(
            WlcmWebhookEndpoints.Path,
            new StringContent(WlcmWebhookSigner.PaymentBody(order.OrderId, paymentId, 2), Encoding.UTF8, "application/json"),
            Ct);

        Assert.Contains(response.StatusCode, new[] { HttpStatusCode.Unauthorized, HttpStatusCode.NotFound });
        Assert.Equal(InvoiceStatus.Pending, (await InvoiceAsync(invoice.Id)).Status);
    }

    private static long NextPaymentId() => Random.Shared.NextInt64(1_000_000_000, 9_000_000_000);

    /// <summary>A pending invoice of a new cook with its WLCM order opened through a pay tap.</summary>
    private async Task<(SeededCook Cook, Invoice Invoice, FakeWlcmApi.FakeOrder Order)> OpenAsync()
    {
        await CardAsync(Services);
        var cook = await CookAsync(Services, CookStatus.Active, lastActiveAt: DateTimeOffset.UtcNow, name: "Webhook " + Guid.NewGuid().ToString("N")[..8]);
        var invoice = await BillingSeed.InvoiceAsync(Services, cook.CookId, new DateOnly(2026, 11, 1), DateTimeOffset.UtcNow.AddDays(3), amount: 150_000);
        using var client = fixture.Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var tap = await client.GetAsync($"/pay/{Services.GetRequiredService<InvoicePayRefs>().Create(invoice.Id)}/click", Ct);
        Assert.Equal(HttpStatusCode.Redirect, tap.StatusCode);
        var order = Assert.Single(Wlcm.OrdersWithExternalPrefix($"test-inv-{invoice.Id}"), entry => entry.ExternalId == $"test-inv-{invoice.Id}");
        return (cook, invoice, order);
    }

    private async Task<HttpResponseMessage> PostAsync(string body)
    {
        using var client = fixture.Factory.CreateClient();
        return await client.PostAsync(WlcmWebhookEndpoints.Path, new StringContent(body, Encoding.UTF8, "application/json"), Ct);
    }

    private int StatusCalls(long orderId) =>
        Wlcm.Requests.Count(request => request.Method == "GET" && request.Path == $"{FakeWlcmApi.OrderPathPrefix}{orderId}/status");

    private Task<Invoice> InvoiceAsync(long id) =>
        WithDbAsync(Services, db => db.Invoices.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking().SingleAsync(entry => entry.Id == id, Ct));

    private async Task<(InvoicePaymentOrderStatus Status, long? PaymentId)> RowAsync(long wlcmOrderId)
    {
        var row = await WithDbAsync(Services, db => db.InvoicePaymentOrders.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .SingleAsync(entry => entry.WlcmOrderId == wlcmOrderId, Ct));
        return (row.Status, row.PaymentId);
    }

    private Task<List<Domain.Platform.AuditLogEntry>> AuditAsync(long invoiceId) =>
        WithDbAsync(Services, db => db.AuditLog.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .Where(entry => entry.Entity == "invoice" && entry.EntityId == invoiceId.ToString() && entry.Action == "invoice.paid_online").ToListAsync(Ct));

    private async Task<List<string>> PaidMessagesAsync(SeededCook cook) =>
        [.. (await TextsAsync(cook.OwnerTelegramId)).Where(text => text.Contains("qabul qilindi", StringComparison.Ordinal))];

    /// <summary>The owner's alerts about this cook (every test's owner alerts reach every owner).</summary>
    private async Task<List<string>> OwnerTextsAsync(SeededAdmin owner, SeededCook cook)
    {
        var name = (await LoadCookAsync(Services, cook.CookId)).DisplayName;
        return [.. (await TextsAsync(owner.TelegramId)).Where(text => text.Contains(name, StringComparison.Ordinal))];
    }

    private async Task<List<string>> TextsAsync(long chatId)
    {
        var payloads = await WithDbAsync(Services, db => db.OutboxMessages
            .Where(message => message.ChatId == chatId && message.Payload != null)
            .OrderBy(message => message.Id).Select(message => message.Payload!).ToListAsync(Ct));
        return [.. payloads.Select(payload => JsonNode.Parse(payload)?["text"]?.GetValue<string>()).OfType<string>()];
    }
}
