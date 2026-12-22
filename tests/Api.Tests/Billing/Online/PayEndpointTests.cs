using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Billing.Online;
using Preppa.Api.Tests.Seed;
using Preppa.Api.Tests.Telegram;
using Preppa.Domain.Cooks;
using Preppa.Domain.Finance;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Tests.Shared;
using static Preppa.Api.Tests.Billing.BillingSeed;
using static Preppa.Api.Tests.Owner.StatsSeed;

namespace Preppa.Api.Tests.Billing.Online;

/// <summary>
/// Step 19c: a pay button opens <c>/pay/{ref}/{app}</c>, which creates the invoice's one WLCM order (or reuses it) and
/// redirects to the app's checkout. Taps in parallel, a retried external id, a dropped connection, a closed browser, a
/// paid or cancelled invoice and an order WLCM cancelled each end in one order and a page in the cook's language.
/// </summary>
[Collection(BillingCollection.Name)]
public sealed class PayEndpointTests
{
    private readonly ApiPostgresFixture fixture;

    public PayEndpointTests(ApiPostgresFixture fixture)
    {
        this.fixture = fixture;
        fixture.Factory.Wlcm.ClearScripted();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IServiceProvider Services => fixture.Services;

    private FakeWlcmApi Wlcm => fixture.Factory.Wlcm;

    [Fact]
    public async Task Pay_FirstTap_CreatesOrder_RedirectsToCheckout()
    {
        var invoice = await SeedAsync();

        using var response = await TapAsync(invoice, "click");

        var order = Assert.Single(OrdersOf(invoice));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal($"{FakeWlcmApi.CheckoutBase}/click/{order.OrderId}", response.Headers.Location!.ToString());
        Assert.Equal(($"test-inv-{invoice.Id}", invoice.Amount), (order.ExternalId, order.Amount));
        var row = Assert.Single(await RowsAsync(invoice));
        Assert.Equal((InvoicePaymentOrderStatus.Open, order.OrderId, InvoicePaymentMethod.Click), (row.Status, row.WlcmOrderId, row.LastProvider));
    }

    [Fact]
    public async Task Pay_SecondProvider_ReusesOrder()
    {
        var invoice = await SeedAsync();
        (await TapAsync(invoice, "click")).Dispose();

        using var response = await TapAsync(invoice, "payme");

        var order = Assert.Single(OrdersOf(invoice));
        Assert.Equal($"{FakeWlcmApi.CheckoutBase}/payme/{order.OrderId}", response.Headers.Location!.ToString());
        Assert.Single(CreatesOf(invoice));
        Assert.Equal(InvoicePaymentMethod.Payme, Assert.Single(await RowsAsync(invoice)).LastProvider);
    }

    [Fact]
    public async Task Pay_ParallelTaps_CreateOneOrder()
    {
        var invoice = await SeedAsync();
        Wlcm.DelayNext(FakeWlcmApi.CreatePath, TimeSpan.FromSeconds(1));

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => TapAsync(invoice, "click")));

        Assert.All(responses, response => Assert.Contains(response.StatusCode, new[] { HttpStatusCode.Redirect, HttpStatusCode.OK }));
        Assert.Contains(responses, response => response.StatusCode == HttpStatusCode.Redirect);
        Assert.Single(CreatesOf(invoice));
        Assert.Single(OrdersOf(invoice));
        foreach (var response in responses)
        {
            response.Dispose();
        }
    }

    [Fact]
    public async Task Pay_Conflict_RetriesWithSuffixAtOnce()
    {
        var invoice = await SeedAsync();
        Wlcm.FailNext(FakeWlcmApi.CreatePath, HttpStatusCode.Conflict);

        using var response = await TapAsync(invoice, "click");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal([$"test-inv-{invoice.Id}", $"test-inv-{invoice.Id}-r1"], CreatesOf(invoice));
        var rows = await RowsAsync(invoice);
        Assert.Equal([InvoicePaymentOrderStatus.Unknown, InvoicePaymentOrderStatus.Open], rows.Select(row => row.Status));
    }

    [Fact]
    public async Task Pay_CreateOutcomeUnknown_NextTapRetriesWithNewExternalId()
    {
        var invoice = await SeedAsync();
        Wlcm.DropNext(FakeWlcmApi.CreatePath);

        using var first = await TapAsync(invoice, "click");
        Assert.Equal(HttpStatusCode.BadGateway, first.StatusCode);
        Assert.Contains("text/html", first.Content.Headers.ContentType!.ToString(), StringComparison.Ordinal);
        Assert.Equal(InvoicePaymentOrderStatus.Unknown, Assert.Single(await RowsAsync(invoice)).Status);

        using var second = await TapAsync(invoice, "click");

        Assert.Equal(HttpStatusCode.Redirect, second.StatusCode);
        Assert.Equal([$"test-inv-{invoice.Id}", $"test-inv-{invoice.Id}-r1"], CreatesOf(invoice));
    }

    [Fact]
    public async Task Pay_ClientAborts_RowDoesNotStayCreating()
    {
        var invoice = await SeedAsync();
        Wlcm.DelayNext(FakeWlcmApi.CreatePath, TimeSpan.FromSeconds(2));
        using var client = Client();
        using var abort = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        // The browser closes while WLCM is still creating the order.
        var tap = client.GetAsync(PayUrl(invoice, "click"), abort.Token);
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (CreatesOf(invoice).Count == 0 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20, Ct);
        }

        Assert.Single(CreatesOf(invoice));
        await abort.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => tap);

        InvoicePaymentOrder row;
        do
        {
            await Task.Delay(200, Ct);
            row = Assert.Single(await RowsAsync(invoice));
        }
        while (row.Status == InvoicePaymentOrderStatus.Creating && DateTime.UtcNow < deadline);

        Assert.Equal(InvoicePaymentOrderStatus.Open, row.Status);
        Assert.Equal(Assert.Single(OrdersOf(invoice)).OrderId, row.WlcmOrderId);
    }

    [Fact]
    public async Task Pay_PaidInvoice_ShowsPaidPage_NoWlcmCall()
    {
        var invoice = await SeedAsync(status: InvoiceStatus.Paid);
        var before = Wlcm.Requests.Count;

        using var response = await TapAsync(invoice, "click");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("To&#39;langan", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(before, Wlcm.Requests.Count);
        Assert.Empty(await RowsAsync(invoice));
    }

    [Fact]
    public async Task Pay_CancelledInvoice_ShowsCancelledPage()
    {
        var invoice = await SeedAsync(status: InvoiceStatus.Cancelled);

        using var response = await TapAsync(invoice, "click");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Bekor qilingan", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Empty(await RowsAsync(invoice));
    }

    [Fact]
    public async Task Pay_OrderCancelledInWlcm_NextTapCreatesNew()
    {
        var invoice = await SeedAsync();
        (await TapAsync(invoice, "click")).Dispose();
        var first = Assert.Single(OrdersOf(invoice));
        Wlcm.CancelInWlcm(first.OrderId);

        using var failed = await TapAsync(invoice, "click");
        Assert.Equal(HttpStatusCode.BadGateway, failed.StatusCode);
        Assert.Equal(InvoicePaymentOrderStatus.Cancelled, Assert.Single(await RowsAsync(invoice)).Status);

        using var again = await TapAsync(invoice, "click");

        Assert.Equal(HttpStatusCode.Redirect, again.StatusCode);
        var second = OrdersOf(invoice)[1];
        Assert.Equal($"test-inv-{invoice.Id}-r1", second.ExternalId);
        Assert.Equal($"{FakeWlcmApi.CheckoutBase}/click/{second.OrderId}", again.Headers.Location!.ToString());
    }

    [Fact]
    public async Task Pay_OrderUnknownToWlcm_NextTapCreatesNew()
    {
        // The keys changed (sandbox → production) while the order was open: WLCM answers 404 for it from now on.
        var invoice = await SeedAsync();
        (await TapAsync(invoice, "click")).Dispose();
        Wlcm.Forget(Assert.Single(OrdersOf(invoice)).OrderId);

        using var failed = await TapAsync(invoice, "click");
        Assert.Equal(HttpStatusCode.BadGateway, failed.StatusCode);
        Assert.Equal(InvoicePaymentOrderStatus.Unknown, Assert.Single(await RowsAsync(invoice)).Status);

        using var again = await TapAsync(invoice, "click");

        Assert.Equal(HttpStatusCode.Redirect, again.StatusCode);
        var second = Assert.Single(OrdersOf(invoice));
        Assert.Equal($"test-inv-{invoice.Id}-r1", second.ExternalId);
        Assert.Equal($"{FakeWlcmApi.CheckoutBase}/click/{second.OrderId}", again.Headers.Location!.ToString());
    }

    [Theory]
    [InlineData("refuses")]
    [InlineData("silent")]
    public async Task Pay_BotNameUnknown_TelegramDown_StillOpensTheApp(string telegram)
    {
        // A host that has just started does not know the platform bot's username. It is only where the app sends the payer
        // back to, so a Telegram that fails (or never answers) must not stop the payment.
        var invoice = await SeedAsync();
        await using var factory = new ApiFactory(fixture.ConnectionString);
        var bot = TelegramUpdates.PlatformBotId(factory.Services);
        if (telegram == "silent")
        {
            factory.Telegram.Hold(bot, "getMe", _ => true);
        }
        else
        {
            factory.Telegram.Enqueue(bot, "getMe", FakeTelegramResponse.Error(502, "Bad Gateway"));
        }

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.Timeout = TimeSpan.FromSeconds(20);

        using var first = await client.GetAsync(PayUrl(invoice, "click"), Ct);

        Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);
        Assert.Equal(InvoicePaymentOrderStatus.Open, Assert.Single(await RowsAsync(invoice)).Status);
        Assert.Equal("https://t.me/", LastReturnUrl());

        // Telegram is back: the next link brings the payer to the bot again.
        using var second = await client.GetAsync(PayUrl(invoice, "click"), Ct);

        Assert.Equal(HttpStatusCode.Redirect, second.StatusCode);
        Assert.Equal("https://t.me/" + factory.Telegram.UsernameOf(bot), LastReturnUrl());

        string LastReturnUrl() =>
            JsonNode.Parse(factory.Wlcm.Requests.Last(request => request.Path == FakeWlcmApi.LinkPath).Body)!["return_url"]!.GetValue<string>();
    }

    [Fact]
    public async Task Pay_LinkFailsButOrderPaid_AppliesPayment()
    {
        var invoice = await SeedAsync();
        (await TapAsync(invoice, "click")).Dispose();
        var order = Assert.Single(OrdersOf(invoice));
        Wlcm.Pay(order.OrderId, "click", Random.Shared.NextInt64(1_000_000, 9_000_000_000));
        Wlcm.FailNext(FakeWlcmApi.LinkPath, HttpStatusCode.InternalServerError);

        using var response = await TapAsync(invoice, "click");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("To&#39;langan", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        var stored = await WithDbAsync(Services, db => db.Invoices.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking().SingleAsync(entry => entry.Id == invoice.Id, Ct));
        Assert.Equal((InvoiceStatus.Paid, InvoicePaymentMethod.Click), (stored.Status, stored.Method));
    }

    [Fact]
    public async Task Pay_BadRefOrProvider_404()
    {
        var invoice = await SeedAsync();
        var reference = Services.GetRequiredService<InvoicePayRefs>().Create(invoice.Id);
        var tampered = reference[..^1] + (reference[^1] == '0' ? '1' : '0');
        using var client = Client();

        foreach (var url in new[] { $"/pay/{tampered}/click", $"/pay/{reference}/uzum", $"/pay/{reference}/cash", $"/pay/{reference}/Click", $"/pay/{invoice.Id}/click" })
        {
            using var response = await client.GetAsync(url, Ct);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Contains("Havola ishlamaydi", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        Assert.Empty(await RowsAsync(invoice));
    }

    [Fact]
    public async Task Pay_Disabled_404()
    {
        var invoice = await SeedAsync();
        await using var factory = new ApiFactory(
            fixture.ConnectionString,
            new Dictionary<string, string?> { ["Wlcm:ApiKey"] = "", ["Wlcm:ApiSecret"] = "", ["Wlcm:WebhookSecret"] = "" });
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.GetAsync(PayUrl(invoice, "click"), Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(await RowsAsync(invoice));
    }

    [Fact]
    public async Task Pay_SandboxKeysInProduction_OpensOnlyForListedCooks()
    {
        var (tester, other) = (await SeedAsync(), await SeedAsync());
        await using var factory = SandboxHost.Create(fixture.ConnectionString, tester.CookId.ToString());
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var refused = await client.GetAsync(PayUrl(other, "click"), Ct);
        Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
        Assert.Contains("Havola ishlamaydi", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Empty(factory.Wlcm.Requests);
        Assert.Empty(await RowsAsync(other));

        using var opened = await client.GetAsync(PayUrl(tester, "click"), Ct);
        Assert.Equal(HttpStatusCode.Redirect, opened.StatusCode);
        Assert.Equal(InvoicePaymentOrderStatus.Open, Assert.Single(await RowsAsync(tester)).Status);
    }

    [Fact]
    public async Task Pay_RateLimit_429()
    {
        var invoice = await SeedAsync();
        await using var factory = new ApiFactory(fixture.ConnectionString, new Dictionary<string, string?> { ["Wlcm:PayPermitsPerMinute"] = "2" });
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var statuses = new List<HttpStatusCode>();
        string? body = null;
        for (var i = 0; i < 3; i++)
        {
            using var response = await client.GetAsync(PayUrl(invoice, "click"), Ct);
            statuses.Add(response.StatusCode);
            body = await response.Content.ReadAsStringAsync(Ct);
        }

        Assert.Equal([HttpStatusCode.Redirect, HttpStatusCode.Redirect, HttpStatusCode.TooManyRequests], statuses);
        Assert.Contains("Juda ko&#39;p urinish", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Pay_PageInCooksLanguage()
    {
        var invoice = await SeedAsync(language: Language.Ru);
        Wlcm.FailNext(FakeWlcmApi.CreatePath, HttpStatusCode.BadRequest, """{"error":"invalid_amount"}""");

        using var response = await TapAsync(invoice, "click");

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Contains("Платёжный сервис", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal("no-store", response.Headers.CacheControl!.ToString());
        Assert.Equal("no-referrer", Assert.Single(response.Headers.GetValues("Referrer-Policy")));
        Assert.Equal("default-src 'none'; style-src 'unsafe-inline'", Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
        Assert.Equal(InvoicePaymentOrderStatus.Failed, Assert.Single(await RowsAsync(invoice)).Status);
    }

    private HttpClient Client() => fixture.Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private string PayUrl(Invoice invoice, string provider) =>
        $"/pay/{Services.GetRequiredService<InvoicePayRefs>().Create(invoice.Id)}/{provider}";

    private async Task<HttpResponseMessage> TapAsync(Invoice invoice, string provider)
    {
        using var client = Client();
        return await client.GetAsync(PayUrl(invoice, provider), Ct);
    }

    /// <summary>A pending 150 000 invoice of a new cook whose owner speaks <paramref name="language"/>.</summary>
    private async Task<Invoice> SeedAsync(InvoiceStatus status = InvoiceStatus.Pending, Language language = Language.Uz)
    {
        var cook = await CookAsync(Services, CookStatus.Active, lastActiveAt: DateTimeOffset.UtcNow, language: language);
        return await InvoiceAsync(Services, cook.CookId, new DateOnly(2026, 11, 1), DateTimeOffset.UtcNow.AddDays(3), amount: 150_000, status: status);
    }

    private static bool OfInvoice(string externalId, Invoice invoice) =>
        externalId == $"test-inv-{invoice.Id}" || externalId.StartsWith($"test-inv-{invoice.Id}-r", StringComparison.Ordinal);

    private List<FakeWlcmApi.FakeOrder> OrdersOf(Invoice invoice) =>
        [.. Wlcm.OrdersWithExternalPrefix("test-inv-").Where(order => OfInvoice(order.ExternalId, invoice))];

    /// <summary>The external ids of every create request for the invoice, in order (failed ones too).</summary>
    private List<string> CreatesOf(Invoice invoice) =>
        [.. Wlcm.Requests.Where(request => request.Method == "POST" && request.Path == FakeWlcmApi.CreatePath)
            .Select(request => JsonNode.Parse(request.Body)!["external_id"]!.GetValue<string>())
            .Where(externalId => OfInvoice(externalId, invoice))];

    private Task<List<InvoicePaymentOrder>> RowsAsync(Invoice invoice) =>
        WithDbAsync(Services, db => db.InvoicePaymentOrders.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .Where(row => row.InvoiceId == invoice.Id).OrderBy(row => row.Attempt).ToListAsync(Ct));
}
