using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Preppa.Api.Auth;

public sealed record ImpersonationExchangeRequest(string? Code);

/// <summary>The Mini App's side of "Oshpaz nomidan kirish" (<see cref="ImpersonationSessions"/>).</summary>
public static class ImpersonationAuthEndpoints
{
    public static IEndpointRouteBuilder MapImpersonationAuthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/auth/impersonation/exchange", ExchangeAsync).AllowAnonymous().LimitByAddress(AddressLimit.ImpersonationExchange);
        endpoints.MapPost("/api/auth/impersonation/end", EndAsync).RequireAuthorization(Policies.Cook);
        return endpoints;
    }

    /// <summary>
    /// <c>POST /api/auth/impersonation/exchange</c>: anonymous, the one-time code from the URL's <c>#imp=</c> for a cook
    /// token; an unknown, used or expired code gets 400 <c>invalid_code</c>.
    /// </summary>
    private static async Task<Results<Ok<ImpersonationTokenResponse>, ProblemHttpResult>> ExchangeAsync(
        ImpersonationExchangeRequest? request, ImpersonationSessions sessions, CancellationToken cancellationToken) =>
        await sessions.ExchangeAsync(request?.Code, cancellationToken) is { } token
            ? TypedResults.Ok(token)
            : Cooks.CookProblems.BadRequest("invalid_code", "The link is unknown, used or expired.");

    /// <summary><c>POST /api/auth/impersonation/end</c>: "Chiqish". The cook's own token has no session to end: 403.</summary>
    private static async Task<Results<NoContent, ForbidHttpResult>> EndAsync(
        ClaimsPrincipal user, ImpersonationSessions sessions, CancellationToken cancellationToken)
    {
        if (user.GetImpersonation() is not { } impersonation)
        {
            return TypedResults.Forbid();
        }

        await sessions.EndAsync(impersonation.SessionId, cancellationToken);
        return TypedResults.NoContent();
    }
}
