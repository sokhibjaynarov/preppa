using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Preppa.Api.Billing.Online;
using Preppa.Domain.Finance;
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
