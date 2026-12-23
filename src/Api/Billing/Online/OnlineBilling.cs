using Microsoft.Extensions.Options;
using Preppa.Domain.Finance;
using Preppa.Infrastructure.Telegram;
using Wlcm;

namespace Preppa.Api.Billing.Online;

/// <summary>
/// Whether invoices can be paid through an app (step 19c): on only with the WLCM keys and a public API origin
/// (<c>Telegram:WebhookBaseUrl</c>, where /pay and the webhook live). Off, billing works as before. What a cook sees and
/// what is written on their invoice asks <see cref="IsEnabledFor"/>.
/// </summary>
public sealed partial class OnlineBilling
{
    /// <summary>Null: every cook.</summary>
    private readonly IReadOnlySet<long>? _onlyCooks;

    public OnlineBilling(
        IOptions<WlcmBillingOptions> options, IOptions<TelegramOptions> telegram, IHostEnvironment environment, ILogger<OnlineBilling> logger)
    {
        Options = options.Value;
        var origin = telegram.Value.WebhookBaseUrl.TrimEnd('/');
        IsEnabled = !string.IsNullOrWhiteSpace(Options.ApiKey) && origin.Length > 0;
        Providers = OnlineProviders.TryParseList(Options.Providers, out var providers) ? providers : [];
        PayBaseUrl = origin + "/pay";
        WebhookUrl = origin + WlcmWebhookPath;

        // Anything but "Production" is sandbox: the package takes Sandbox when nothing is set.
        var realKeys = WlcmEnvironments.TryParse(Options.Environment, out var wlcm) && wlcm == WlcmEnvironment.Production;
        if (IsEnabled && !realKeys && environment.IsProduction())
        {
            _onlyCooks = WlcmBillingOptions.TryParseSandboxCookIds(Options.SandboxCookIds, out var cooks) ? cooks : new HashSet<long>();
            LogSandboxInProduction(logger, _onlyCooks switch
            {
                null => "every cook",
                { Count: 0 } => "no cook",
                var listed => "only the cooks " + string.Join(", ", listed.Order()),
            });
        }
    }

    /// <summary>Where WLCM posts payment events.</summary>
    public const string WlcmWebhookPath = "/wlcm/webhook";

    public WlcmBillingOptions Options { get; }

    public bool IsEnabled { get; }

    /// <summary>
    /// Whether this cook's invoices can be paid through an app: the one decision behind the message's buttons and text,
    /// /pay and writing a payment. A sandbox payment is not money, so in production sandbox keys serve only the cooks of
    /// <c>Wlcm:SandboxCookIds</c> (the owner's own test cook); for every other cook the apps are off.
    /// </summary>
    public bool IsEnabledFor(long cookId) => IsEnabled && (_onlyCooks is null || _onlyCooks.Contains(cookId));

    /// <summary>The apps offered, in button order.</summary>
    public IReadOnlyList<InvoicePaymentMethod> Providers { get; }

    public string OrderPrefix => Options.OrderPrefix;

    /// <summary><c>{WebhookBaseUrl}/pay</c>: a pay link is <c>{PayBaseUrl}/{ref}/{app}</c>.</summary>
    public string PayBaseUrl { get; }

    public string WebhookUrl { get; }

    [LoggerMessage(Level = LogLevel.Warning, Message = "WLCM has sandbox keys in production: payment apps are on for {Cooks} (Wlcm:SandboxCookIds)")]
    private static partial void LogSandboxInProduction(ILogger logger, string cooks);
}
