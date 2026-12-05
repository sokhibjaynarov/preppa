using Microsoft.AspNetCore.Http.HttpResults;
using Oshpazim.Api.Cooks;
using Oshpazim.Infrastructure.Courier;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Api.Courier;

/// <summary>
/// The courier's only credential (step 13 decision 4): the link token in <see cref="Header"/>, never in the API URL,
/// so request logs and Sentry (which record URLs) never see it. A missing, unknown, expired or revoked token, and any
/// JWT, get one and the same 404 <c>courier_link_unavailable</c> (no reason given). An active link sets the request's
/// tenant to its cook and leaves its <see cref="CourierScope"/> for the handler.
/// </summary>
public sealed class CourierScopeFilter(TimeProvider clock, CourierMissLimiter misses) : IEndpointFilter
{
    public const string Header = "X-Courier-Token";

    private static readonly object ScopeKey = new();

    public static CourierScope ScopeOf(HttpContext context) =>
        context.Items[ScopeKey] as CourierScope ?? throw new InvalidOperationException("No courier scope on this request.");

    public static ProblemHttpResult Unavailable() =>
        CookProblems.Problem(StatusCodes.Status404NotFound, "courier_link_unavailable", "This link does not work. Ask the cook for a new one.");

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var services = http.RequestServices;
        var token = http.Request.Headers[Header].ToString();
        var scope = await CourierLinks.FindActiveAsync(services.GetRequiredService<OshpazimDbContext>(), token, clock.GetUtcNow(), http.RequestAborted);
        if (scope is null)
        {
            return misses.TryTake()
                ? Unavailable()
                : CookProblems.Problem(StatusCodes.Status429TooManyRequests, "too_many_requests", "Too many requests.");
        }

        services.GetRequiredService<CookTenant>().SetCook(scope.CookId);
        http.Items[ScopeKey] = scope;
        return await next(context);
    }
}
