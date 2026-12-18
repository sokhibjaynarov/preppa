using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Preppa.Api.Auth;

/// <summary>
/// Per-user rate limits (SPEC "Boshqa qoidalar": the order API takes up to 30 requests a minute from one user).
/// Partitioned by the JWT subject; a refused request gets 429. In memory: a restart starts the windows afresh.
/// </summary>
public static class RateLimits
{
    /// <summary>Placing, changing and cancelling orders (customer and cook): 30 a minute per user.</summary>
    public const string Orders = "orders";

    /// <summary>Step 16: card receipt uploads, per customer (each one is a 10 MB image, re-encoded and encrypted).</summary>
    public const string Receipts = "receipts";

    /// <summary>"Send the location through the bot" (each one is a bot message): 5 a minute per user.</summary>
    public const string LocationRequests = "location-requests";

    /// <summary>
    /// The anonymous courier routes (step 13): per link, by its token's hash (<see cref="Courier.CourierOptions"/>);
    /// tokens that open nothing also share one small bucket (<see cref="Courier.CourierMissLimiter"/>).
    /// </summary>
    public const string Courier = "courier";

    /// <summary>
    /// Step 19c: the anonymous pay links (<c>/pay/{ref}/{app}</c>), per invoice of a valid ref
    /// (<see cref="Billing.Online.PayEndpoints.PartitionKey"/>), <c>Wlcm:PayPermitsPerMinute</c> (20) a minute.
    /// </summary>
    public const string InvoicePay = "invoice-pay";

    public static IServiceCollection AddPreppaRateLimits(this IServiceCollection services) =>
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = (context, cancellationToken) => Billing.Online.PayEndpoints.RejectedAsync(context.HttpContext, cancellationToken);
            options.AddPolicy(Orders, context => PerUser(context, 30, TimeSpan.FromMinutes(1)));
            options.AddPolicy(Receipts, context => PerUser(context, 10, TimeSpan.FromMinutes(1)));
            options.AddPolicy(LocationRequests, context => PerUser(context, 5, TimeSpan.FromMinutes(1)));
            options.AddPolicy(Courier, context => RateLimitPartition.GetFixedWindowLimiter(
                Api.Courier.CourierEndpoints.PartitionKey(context),
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = context.RequestServices.GetRequiredService<IOptions<Api.Courier.CourierOptions>>().Value.PermitsPerMinute,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                }));
            options.AddPolicy(InvoicePay, context => RateLimitPartition.GetFixedWindowLimiter(
                Billing.Online.PayEndpoints.PartitionKey(context),
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = context.RequestServices.GetRequiredService<IOptions<Billing.Online.WlcmBillingOptions>>().Value.PayPermitsPerMinute,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                }));
        });

    private static RateLimitPartition<string> PerUser(HttpContext context, int permits, TimeSpan window) =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.User.FindFirstValue(AuthClaims.Subject) ?? "anonymous",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = permits, Window = window, QueueLimit = 0 });
}
