using System.Collections.Frozen;

namespace Preppa.Api.Http;

/// <summary>
/// What an error report to Sentry may say about the request it comes from. <c>SendDefaultPii = false</c> leaves out users,
/// cookies and headers named like a secret, but not the visitor's address in the proxies' headers, nor the query string (a
/// cook searches customers by name and phone). Personal data stays on the server in Uzbekistan (SPEC "Arxitektura").
/// </summary>
internal static class SentryPrivacy
{
    /// <summary>ASP.NET Core's "Request starting … /path?query" lines, which the SDK would keep as breadcrumbs.</summary>
    private const string RequestLines = "Microsoft.AspNetCore.Hosting.Diagnostics";

    /// <summary>
    /// The headers that help to find a fault and say nothing about the person. An allow list, so a proxy's new header stays
    /// here. Not <c>Referer</c>: the address of a courier page is its token.
    /// </summary>
    private static readonly FrozenSet<string> KeptHeaders = FrozenSet.ToFrozenSet(
        ["Accept", "Accept-Language", "Content-Length", "Content-Type", "Host", "User-Agent"], StringComparer.OrdinalIgnoreCase);

    public static void KeepPersonalDataHere(this SentryOptions options)
    {
        options.SendDefaultPii = false;
        options.SetBeforeBreadcrumb(breadcrumb => breadcrumb.Category == RequestLines ? null : breadcrumb);
        options.SetBeforeSend(report =>
        {
            report.Request.QueryString = null;
            foreach (var header in report.Request.Headers.Keys.Where(name => !KeptHeaders.Contains(name)).ToList())
            {
                report.Request.Headers.Remove(header);
            }

            return report;
        });
    }
}
