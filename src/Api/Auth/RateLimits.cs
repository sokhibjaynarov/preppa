using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace Oshpazim.Api.Auth;

/// <summary>
/// Per-user rate limits (SPEC "Boshqa qoidalar": the order API takes up to 30 requests a minute from one user).
/// Partitioned by the JWT subject; a refused request gets 429. In memory: a restart starts the windows afresh.
/// </summary>
public static class RateLimits
{
    /// <summary>Placing, changing and cancelling orders (customer and cook): 30 a minute per user.</summary>
    public const string Orders = "orders";

    /// <summary>"Mening ofisim yo'q": each request messages the cook, so 3 an hour per user.</summary>
    public const string OfficeRequests = "office-requests";

    public static IServiceCollection AddOshpazimRateLimits(this IServiceCollection services) =>
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(Orders, context => PerUser(context, 30, TimeSpan.FromMinutes(1)));
            options.AddPolicy(OfficeRequests, context => PerUser(context, 3, TimeSpan.FromHours(1)));
        });

    private static RateLimitPartition<string> PerUser(HttpContext context, int permits, TimeSpan window) =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.User.FindFirstValue(AuthClaims.Subject) ?? "anonymous",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = permits, Window = window, QueueLimit = 0 });
}
