using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace Preppa.Api.Billing.Online;

/// <summary>
/// Step 19c: paying an invoice through a payment app (WLCM). The <c>Wlcm</c> section also holds the package's own keys
/// (<c>Environment</c>, <c>ApiKey</c>, <c>ApiSecret</c>, <c>Timeout</c>); these are Preppa's. Keys are secrets: never log them.
/// </summary>
public sealed class WlcmBillingOptions
{
    public const string SectionName = "Wlcm";

    /// <summary>Empty: online payment is off (no buttons, no /pay, no webhook, no reconcile).</summary>
    public string ApiKey { get; set; } = "";

    public string ApiSecret { get; set; } = "";

    /// <summary>The secret WLCM signs webhook deliveries with; Preppa chooses it (<c>openssl rand -base64 32</c>).</summary>
    public string WebhookSecret { get; set; } = "";

    /// <summary>The apps offered, comma separated, in button order. Sandbox covers only Click and Payme.</summary>
    public string Providers { get; set; } = "click,payme";

    /// <summary>
    /// Starts every WLCM <c>external_id</c> (<c>&lt;prefix&gt;-inv-&lt;id&gt;</c>): environments sharing one WLCM key
    /// (dev, test server) never collide on an invoice id. Lowercase letters and digits, 1–16.
    /// </summary>
    public string OrderPrefix { get; set; } = "preppa";

    /// <summary>Register the webhook URL with WLCM on start (tests turn it off).</summary>
    public bool RegisterWebhook { get; set; } = true;

    /// <summary>Taps on one invoice's pay links per minute (each one calls WLCM).</summary>
    public int PayPermitsPerMinute { get; set; } = 20;
}

internal sealed partial class WlcmBillingOptionsValidator : IValidateOptions<WlcmBillingOptions>
{
    public ValidateOptionsResult Validate(string? name, WlcmBillingOptions options)
    {
        var failures = new List<string>();
        var keys = new[] { options.ApiKey, options.ApiSecret, options.WebhookSecret }.Count(value => !string.IsNullOrWhiteSpace(value));
        if (keys is not (0 or 3))
        {
            failures.Add("Wlcm:ApiKey, Wlcm:ApiSecret and Wlcm:WebhookSecret must all be set, or all be empty (online payment off).");
        }

        if (OnlineProviders.TryParseList(options.Providers, out _) is false)
        {
            failures.Add($"Wlcm:Providers must list one or more of {string.Join(", ", OnlineProviders.All.Select(OnlineProviders.Name))}, comma separated.");
        }

        if (!OrderPrefixPattern().IsMatch(options.OrderPrefix))
        {
            failures.Add("Wlcm:OrderPrefix must be 1–16 lowercase letters or digits.");
        }

        if (options.PayPermitsPerMinute is < 1 or > 1000)
        {
            failures.Add("Wlcm:PayPermitsPerMinute must be 1–1000.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    [GeneratedRegex("^[a-z0-9]{1,16}$")]
    private static partial Regex OrderPrefixPattern();
}
