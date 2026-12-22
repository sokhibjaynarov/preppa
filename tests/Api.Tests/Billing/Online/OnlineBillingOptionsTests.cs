using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Preppa.Api.Billing.Online;
using Preppa.Domain.Finance;
using Preppa.Infrastructure.Telegram;
using Wlcm;
using Wlcm.Orders;

namespace Preppa.Api.Tests.Billing.Online;

/// <summary>
/// Step 19c: WLCM is on only with all its keys and a public API origin; a half-configured or misspelled setting stops
/// the start (its value never in the message). Without keys nothing changes for the cook.
/// </summary>
/// <remarks>In the billing collection: the shared host's fake WLCM takes scripted failures from the other WLCM tests.</remarks>
[Collection(BillingCollection.Name)]
public sealed class OnlineBillingOptionsTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void SharedHost_IsEnabled_WithClickAndPayme()
    {
        var billing = fixture.Services.GetRequiredService<OnlineBilling>();

        Assert.True(billing.IsEnabled);
        Assert.Equal([InvoicePaymentMethod.Click, InvoicePaymentMethod.Payme], billing.Providers);
        Assert.Equal("https://api.preppa.test/pay", billing.PayBaseUrl);
        Assert.Equal("test", billing.OrderPrefix);
    }

    [Fact]
    public async Task SharedHost_TalksToFakeWlcm()
    {
        var before = fixture.Factory.Wlcm.Requests.Count;
        using var scope = fixture.Services.CreateScope();
        var client = scope.ServiceProvider.GetRequiredService<IWlcmClient>();

        var order = await client.Orders.CreateAsync(
            new CreateOrderRequest($"options-{Guid.NewGuid():N}", UzsAmount.FromSom(1_000), new Uri("https://t.me/preppa_test_bot"), "test"), Ct);

        Assert.True(order.OrderId > 0);
        Assert.Contains(fixture.Factory.Wlcm.Requests.Skip(before), request => request.Path == "/api/v1/integrations/orders");
    }

    [Fact]
    public async Task NoKeys_IsDisabled_AndNoWlcmClient()
    {
        await using var factory = new ApiFactory(
            UnreachablePostgres.ConnectionString(),
            new Dictionary<string, string?> { ["Wlcm:ApiKey"] = "", ["Wlcm:ApiSecret"] = "", ["Wlcm:WebhookSecret"] = "" });

        Assert.False(factory.Services.GetRequiredService<OnlineBilling>().IsEnabled);
        Assert.Null(factory.Services.GetService<IWlcmClient>());
    }

    [Fact]
    public async Task NoWebhookBaseUrl_IsDisabled()
    {
        await using var factory = new ApiFactory(
            UnreachablePostgres.ConnectionString(),
            new Dictionary<string, string?> { ["Telegram:WebhookBaseUrl"] = "" });

        Assert.False(factory.Services.GetRequiredService<OnlineBilling>().IsEnabled);
    }

    [Fact]
    public async Task PartialKeys_FailStartup_WithoutTheValues()
    {
        await using var factory = new ApiFactory(
            UnreachablePostgres.ConnectionString(),
            new Dictionary<string, string?> { ["Wlcm:WebhookSecret"] = "" });

        var exception = Assert.Throws<OptionsValidationException>(() => factory.CreateClient());

        var message = string.Join(" ", exception.Failures);
        Assert.Contains("Wlcm", message);
        Assert.DoesNotContain("test-key", message);
        Assert.DoesNotContain("test-secret", message);
    }

    [Theory]
    [InlineData("click,foo")]
    [InlineData("")]
    [InlineData("cash")]
    [InlineData("click,,payme")]
    public async Task BadProviders_FailStartup(string providers)
    {
        await using var factory = new ApiFactory(
            UnreachablePostgres.ConnectionString(),
            new Dictionary<string, string?> { ["Wlcm:Providers"] = providers });

        var exception = Assert.Throws<OptionsValidationException>(() => factory.CreateClient());

        Assert.Contains(exception.Failures, failure => failure.Contains("Wlcm:Providers", StringComparison.Ordinal));
    }

    /// <summary>
    /// Sandbox keys in the Production environment serve only the listed cooks; production keys, and any other environment
    /// (local runs, tests), serve every cook.
    /// </summary>
    [Theory]
    [InlineData("Production", "Sandbox", "2, 5", 5, true)]
    [InlineData("Production", "Sandbox", "2, 5", 3, false)]
    [InlineData("Production", "Sandbox", "", 2, false)]
    [InlineData("Production", "", "", 2, false)] // the package's default is the sandbox
    [InlineData("Production", "sandbox", "ALL", 3, true)]
    [InlineData("Production", " production ", "", 3, true)]
    [InlineData("Production", "Production", "2", 3, true)]
    [InlineData("Testing", "Sandbox", "", 3, true)]
    [InlineData("Development", "Sandbox", "2", 3, true)]
    public void SandboxKeys_ServeOnlyListedCooksInProduction(string host, string wlcm, string cooks, long cookId, bool expected)
    {
        var billing = new OnlineBilling(
            Options.Create(new WlcmBillingOptions { ApiKey = "key", Environment = wlcm, SandboxCookIds = cooks }),
            Options.Create(new TelegramOptions { WebhookBaseUrl = "https://api.preppa.test" }),
            new HostingEnvironment { EnvironmentName = host },
            NullLogger<OnlineBilling>.Instance);

        Assert.True(billing.IsEnabled);
        Assert.Equal(expected, billing.IsEnabledFor(cookId));
    }

    [Fact]
    public async Task NoKeys_IsDisabledForEveryCook()
    {
        await using var factory = new ApiFactory(
            UnreachablePostgres.ConnectionString(),
            new Dictionary<string, string?>
            {
                ["Wlcm:ApiKey"] = "", ["Wlcm:ApiSecret"] = "", ["Wlcm:WebhookSecret"] = "", ["Wlcm:SandboxCookIds"] = "2",
            });

        Assert.False(factory.Services.GetRequiredService<OnlineBilling>().IsEnabledFor(2));
    }

    [Theory]
    [InlineData("7, 3", "only the cooks 3, 7")]
    [InlineData("", "no cook")]
    public async Task SandboxKeysInProduction_StartLogsWhoHasTheApps_Once(string cooks, string expected)
    {
        using var logs = new CapturingLoggerProvider();
        await using var factory = SandboxHost.Create(UnreachablePostgres.ConnectionString(), cooks, logs);
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/health", Ct);

        var line = Assert.Single(logs.Entries, entry => entry.Contains("sandbox keys in production", StringComparison.Ordinal));
        Assert.StartsWith("[Warning]", line, StringComparison.Ordinal);
        Assert.Contains($"payment apps are on for {expected} (", line, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("2,x")]
    [InlineData("2,,5")]
    [InlineData("0")]
    [InlineData("-2")]
    [InlineData("2,all")]
    [InlineData("99999999999999999999")]
    public async Task BadSandboxCookIds_FailStartup(string cooks)
    {
        await using var factory = new ApiFactory(
            UnreachablePostgres.ConnectionString(),
            new Dictionary<string, string?> { ["Wlcm:SandboxCookIds"] = cooks });

        var exception = Assert.Throws<OptionsValidationException>(() => factory.CreateClient());

        Assert.Contains(exception.Failures, failure => failure.Contains("Wlcm:SandboxCookIds", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Test")]
    [InlineData("has-dash")]
    [InlineData("seventeen-chars-x")]
    public async Task BadOrderPrefix_FailsStartup(string prefix)
    {
        await using var factory = new ApiFactory(
            UnreachablePostgres.ConnectionString(),
            new Dictionary<string, string?> { ["Wlcm:OrderPrefix"] = prefix });

        var exception = Assert.Throws<OptionsValidationException>(() => factory.CreateClient());

        Assert.Contains(exception.Failures, failure => failure.Contains("Wlcm:OrderPrefix", StringComparison.Ordinal));
    }
}
