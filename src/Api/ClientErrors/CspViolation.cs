using System.Text.Json;
using System.Text.RegularExpressions;

namespace Preppa.Api.ClientErrors;

/// <summary>
/// One thing a browser refused because of a site's Content-Security-Policy: which rule, from where, on which site. Origins
/// only: a page's address can be a courier link, and a blocked address a map tile near somebody's home.
/// </summary>
public sealed partial record CspViolation(string Directive, string Blocked, string Page)
{
    private const string Unknown = "other";

    /// <summary>
    /// The violations in one request, or null when it is no report. Two formats: <c>report-uri</c> sends one
    /// <c>csp-report</c>, the Reporting API a list that may hold other kinds of report (left out).
    /// </summary>
    public static IReadOnlyList<CspViolation>? ReadAll(JsonElement body)
    {
        var isList = body.ValueKind == JsonValueKind.Array;
        var violations = new List<CspViolation>();
        try
        {
            foreach (var report in isList ? body.EnumerateArray().ToList() : [body])
            {
                if (Child(report, "csp-report") is { } legacy)
                {
                    violations.Add(new(
                        DirectiveOf(Text(legacy, "effective-directive") ?? Text(legacy, "violated-directive")),
                        SourceOf(Text(legacy, "blocked-uri")),
                        SourceOf(Text(legacy, "document-uri"))));
                }
                else if (Text(report, "type") == "csp-violation" && Child(report, "body") is { } violation)
                {
                    violations.Add(new(
                        DirectiveOf(Text(violation, "effectiveDirective")),
                        SourceOf(Text(violation, "blockedURL")),
                        SourceOf(Text(violation, "documentURL"))));
                }
                else if (!isList)
                {
                    return null;
                }
            }
        }
        catch (InvalidOperationException)
        {
            return null; // half of a surrogate pair in a text
        }

        return violations;
    }

    /// <summary>"script-src 'self' https://…" of an old browser is "script-src".</summary>
    private static string DirectiveOf(string? directive) => Known(directive?.Split(' ')[0]);

    /// <summary>An origin, a scheme ("data", "chrome-extension") or a word of the standard ("inline", "eval").</summary>
    private static string SourceOf(string? source)
    {
        if (!Uri.TryCreate(source, UriKind.Absolute, out var address))
        {
            return Known(source);
        }

        return Known(address.Scheme is "https" or "http" or "wss" or "ws"
            ? address.GetComponents(UriComponents.SchemeAndServer, UriFormat.UriEscaped)
            : address.Scheme);
    }

    private static string Known(string? value) => value is not null && WordOrOrigin.IsMatch(value) ? value : Unknown;

    private static JsonElement? Child(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var child) && child.ValueKind == JsonValueKind.Object
            ? child
            : null;

    private static string? Text(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var text) && text.ValueKind == JsonValueKind.String
            ? text.GetString()
            : null;

    /// <summary>As browsers write them: a domain in another alphabet is ASCII too ("xn--…").</summary>
    [GeneratedRegex(@"^[a-z][a-z0-9+.\-]{0,39}(?:://[a-z0-9._:\[\]\-]{1,255})?\z")]
    private static partial Regex WordOrOrigin { get; }
}
