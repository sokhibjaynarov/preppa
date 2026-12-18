using System.Globalization;
using Preppa.Api.Auth;
using Preppa.Domain.Users;

namespace Preppa.Api.Billing.Online;

/// <summary>
/// <c>GET /pay/{ref}/{app}</c> (step 19c): the target of a billing message's app button. Anonymous: the signed ref is
/// the only key and it can only pay that invoice. A redirect to the app's checkout, or a small page in the cook's
/// language. Never cached, no referrer, no script (<see cref="UsePayHeaders"/>).
/// </summary>
public static class PayEndpoints
{
    public const string Prefix = "/pay";

    public const string Csp = "default-src 'none'; style-src 'unsafe-inline'";

    public static IEndpointRouteBuilder MapInvoicePayEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(Prefix + "/{reference}/{provider}", PayAsync)
            .AllowAnonymous()
            .RequireRateLimiting(RateLimits.InvoicePay)
            .ExcludeFromDescription();
        return endpoints;
    }

    /// <summary>The /pay headers, set before anything runs, so the 429 and 404 pages carry them too.</summary>
    public static IApplicationBuilder UsePayHeaders(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments(Prefix, StringComparison.Ordinal))
            {
                context.Response.Headers.CacheControl = "no-store";
                context.Response.Headers["Referrer-Policy"] = "no-referrer";
                context.Response.Headers.ContentSecurityPolicy = Csp;
                context.Response.Headers.XContentTypeOptions = "nosniff";
            }

            await next(context);
        });

    /// <summary>
    /// The <see cref="RateLimits.InvoicePay"/> partition: the invoice of a validly signed ref (IP addresses are not reliable
    /// behind the proxy); every invalid ref shares one bucket.
    /// </summary>
    public static string PartitionKey(HttpContext context) =>
        context.RequestServices.GetRequiredService<InvoicePayRefs>().TryRead(context.Request.RouteValues["reference"] as string, out var invoiceId)
            ? "pay:" + invoiceId.ToString(CultureInfo.InvariantCulture)
            : "pay:invalid";

    /// <summary>The 429 page for a refused /pay request (other routes keep the empty 429).</summary>
    public static async ValueTask RejectedAsync(HttpContext context, CancellationToken cancellationToken)
    {
        if (!context.Request.Path.StartsWithSegments(Prefix, StringComparison.Ordinal))
        {
            return;
        }

        var language = Language.Uz;
        if (context.RequestServices.GetRequiredService<InvoicePayRefs>().TryRead(context.Request.RouteValues["reference"] as string, out var invoiceId))
        {
            language = await context.RequestServices.GetRequiredService<InvoicePaymentOrders>().LanguageAsync(invoiceId, cancellationToken);
        }

        context.Response.ContentType = "text/html; charset=utf-8";
        await context.Response.WriteAsync(PayPages.Render(PayPageKind.TooMany, language), cancellationToken);
    }

    private static async Task<IResult> PayAsync(
        string reference,
        string provider,
        OnlineBilling billing,
        InvoicePayRefs refs,
        InvoicePaymentOrders orders,
        CancellationToken cancellationToken)
    {
        if (!billing.IsEnabled
            || !refs.TryRead(reference, out var invoiceId)
            || !OnlineProviders.TryParse(provider, out var method)
            || !billing.Providers.Contains(method))
        {
            return Page(PayPageKind.NotFound, Language.Uz, StatusCodes.Status404NotFound);
        }

        var language = await orders.LanguageAsync(invoiceId, cancellationToken);
        return await orders.LinkAsync(invoiceId, method, cancellationToken) switch
        {
            PayLinkResult.Redirect redirect => Results.Redirect(redirect.Url.AbsoluteUri),
            PayLinkResult.InvoicePaid => Page(PayPageKind.Paid, language, StatusCodes.Status200OK),
            PayLinkResult.InvoiceCancelled => Page(PayPageKind.Cancelled, language, StatusCodes.Status200OK),
            PayLinkResult.Wait => Page(PayPageKind.Wait, language, StatusCodes.Status200OK),
            PayLinkResult.NotFound => Page(PayPageKind.NotFound, language, StatusCodes.Status404NotFound),
            _ => Page(PayPageKind.Unavailable, language, StatusCodes.Status502BadGateway),
        };
    }

    private static IResult Page(PayPageKind kind, Language language, int statusCode) =>
        Results.Content(PayPages.Render(kind, language), "text/html; charset=utf-8", statusCode: statusCode);
}
