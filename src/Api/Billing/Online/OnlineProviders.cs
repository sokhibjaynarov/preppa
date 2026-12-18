using Preppa.Domain.Finance;
using Wlcm;

namespace Preppa.Api.Billing.Online;

/// <summary>The payment apps an invoice can be paid with through WLCM, and their names (step 19c).</summary>
public static class OnlineProviders
{
    public static IReadOnlyList<InvoicePaymentMethod> All { get; } =
    [
        InvoicePaymentMethod.Click, InvoicePaymentMethod.Payme, InvoicePaymentMethod.Uzum,
        InvoicePaymentMethod.Alif, InvoicePaymentMethod.Paylov, InvoicePaymentMethod.Uzqr,
    ];

    /// <summary>The app's code as WLCM and the /pay URL write it: <c>click</c> … <c>uzqr</c>.</summary>
    public static string Name(InvoicePaymentMethod method) => method switch
    {
        InvoicePaymentMethod.Click => "click",
        InvoicePaymentMethod.Payme => "payme",
        InvoicePaymentMethod.Uzum => "uzum",
        InvoicePaymentMethod.Alif => "alif",
        InvoicePaymentMethod.Paylov => "paylov",
        InvoicePaymentMethod.Uzqr => "uzqr",
        _ => throw new ArgumentOutOfRangeException(nameof(method), method, "Not a payment app."),
    };

    /// <summary>The button text: the app's own name, never translated.</summary>
    public static string Label(InvoicePaymentMethod method) => method switch
    {
        InvoicePaymentMethod.Click => "Click",
        InvoicePaymentMethod.Payme => "Payme",
        InvoicePaymentMethod.Uzum => "Uzum",
        InvoicePaymentMethod.Alif => "Alif",
        InvoicePaymentMethod.Paylov => "Paylov",
        InvoicePaymentMethod.Uzqr => "UzQR",
        _ => throw new ArgumentOutOfRangeException(nameof(method), method, "Not a payment app."),
    };

    public static WlcmProvider ToWlcm(InvoicePaymentMethod method) => new(Name(method));

    /// <summary>An app code exactly as written in a URL or the settings (lowercase); cash and card are not apps.</summary>
    public static bool TryParse(string? value, out InvoicePaymentMethod method)
    {
        foreach (var candidate in All)
        {
            if (string.Equals(Name(candidate), value, StringComparison.Ordinal))
            {
                method = candidate;
                return true;
            }
        }

        method = default;
        return false;
    }

    /// <summary><c>Wlcm:Providers</c>: one or more app codes, comma separated (spaces allowed), each once.</summary>
    public static bool TryParseList(string? value, out IReadOnlyList<InvoicePaymentMethod> methods)
    {
        var list = new List<InvoicePaymentMethod>();
        methods = list;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        foreach (var part in value.Split(','))
        {
            if (!TryParse(part.Trim(), out var method))
            {
                return false;
            }

            if (!list.Contains(method))
            {
                list.Add(method);
            }
        }

        return true;
    }

    /// <summary>WLCM's <c>gateway</c> of a paid order, in any letter case; null when it names no known app.</summary>
    public static InvoicePaymentMethod? FromGateway(string? gateway) =>
        TryParse(gateway?.Trim().ToLowerInvariant(), out var method) ? method : null;
}
