using Microsoft.Extensions.Options;
using Preppa.Domain.Finance;
using Preppa.Infrastructure.Telegram;

namespace Preppa.Api.Billing.Online;

/// <summary>
/// Whether invoices can be paid through an app (step 19c): on only with the WLCM keys and a public API origin
/// (<c>Telegram:WebhookBaseUrl</c>, where /pay and the webhook live). Off, billing works as before.
/// </summary>
public sealed class OnlineBilling
{
    public OnlineBilling(IOptions<WlcmBillingOptions> options, IOptions<TelegramOptions> telegram)
    {
        Options = options.Value;
        var origin = telegram.Value.WebhookBaseUrl.TrimEnd('/');
        IsEnabled = !string.IsNullOrWhiteSpace(Options.ApiKey) && origin.Length > 0;
        Providers = OnlineProviders.TryParseList(Options.Providers, out var providers) ? providers : [];
        PayBaseUrl = origin + "/pay";
        WebhookUrl = origin + WlcmWebhookPath;
    }

    /// <summary>Where WLCM posts payment events.</summary>
    public const string WlcmWebhookPath = "/wlcm/webhook";

    public WlcmBillingOptions Options { get; }

    public bool IsEnabled { get; }

    /// <summary>The apps offered, in button order.</summary>
    public IReadOnlyList<InvoicePaymentMethod> Providers { get; }

    public string OrderPrefix => Options.OrderPrefix;

    /// <summary><c>{WebhookBaseUrl}/pay</c>: a pay link is <c>{PayBaseUrl}/{ref}/{app}</c>.</summary>
    public string PayBaseUrl { get; }

    public string WebhookUrl { get; }
}
