using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Preppa.Api.Auth;
using Preppa.Api.Cooks;
using Preppa.Infrastructure.Users;

namespace Preppa.Api.Customers;

/// <summary>
/// "Ma'lumotlarimni o'chirish" (SPEC "Boshqa qoidalar"): the customer's data at every cook, not only at the session's one
/// (<see cref="CustomerEraser"/>). <c>GET</c> is what the question shows: whose cooks, and what has to be settled first.
/// After the 204 the token is nobody's: every request answers 401 <c>session_ended</c> (<see cref="AdminTokenRevalidation"/>).
/// The token of somebody whose own row stays (a cook's owner, an admin, whoever is taking a cook over) lives on: as a
/// customer they begin again from the phone.
/// </summary>
public static class CustomerForgetEndpoints
{
    public static IEndpointRouteBuilder MapCustomerForgetEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/customer").RequireCustomerTenant();
        group.MapGet("forget", StateAsync);
        group.MapPost("forget", ForgetAsync).RequireRateLimiting(RateLimits.Orders);
        return endpoints;
    }

    private static async Task<Ok<ForgetState>> StateAsync(
        ClaimsPrincipal user, CustomerEraser eraser, CancellationToken cancellationToken) =>
        TypedResults.Ok(await eraser.StateAsync(user.GetUserId(), cancellationToken));

    private static async Task<Results<NoContent, ProblemHttpResult>> ForgetAsync(
        ClaimsPrincipal user, CustomerEraser eraser, CancellationToken cancellationToken)
    {
        var result = await eraser.ForgetAsync(user.GetUserId(), cancellationToken);
        return result.State is { } state ? Blocked(state) : TypedResults.NoContent();
    }

    /// <summary>Nothing was erased: something is still open, with the same list as the question's.</summary>
    internal static ProblemHttpResult Blocked(ForgetState state) => CookProblems.Conflict(
        "forget_blocked", "Something is still open between the customer and a cook.", ("cooks", state.Cooks), ("blockers", state.Blockers));
}
