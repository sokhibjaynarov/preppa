using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Preppa.Api.Auth;
using Preppa.Api.Customers;
using Preppa.Infrastructure.Users;

namespace Preppa.Api.Cooks;

/// <summary>
/// "Mijoz ma'lumotini o'chirish" on the customer's card (SPEC "Boshqa qoidalar"), for a phone customer: they have no Mini
/// App to do it in, and are this cook's only. A Telegram customer erases their data themselves, at every cook
/// (<see cref="CustomerForgetEndpoints"/>). It cannot be undone, so an admin acting as the cook may not
/// (<see cref="TenantEndpointExtensions.ImpersonationForbidden"/>).
/// </summary>
public static class CookCustomerForgetEndpoints
{
    public static IEndpointRouteBuilder MapCookCustomerForgetEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGroup("/api/cook/customers").RequireCookTenant()
            .MapPost("{id:long}/forget", ForgetAsync).RequireRateLimiting(RateLimits.Orders);
        return endpoints;
    }

    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> ForgetAsync(
        long id, ClaimsPrincipal user, HttpContext http, CustomerEraser eraser, CancellationToken cancellationToken)
    {
        var result = await eraser.ForgetPhoneCustomerAsync(user.GetCookId(), id, http.GetAuditActor(), cancellationToken);
        return result switch
        {
            { Outcome: ForgetOutcome.Forgotten } => TypedResults.NoContent(),
            { Outcome: ForgetOutcome.Blocked, State: { } state } => CustomerForgetEndpoints.Blocked(state),
            { Outcome: ForgetOutcome.HasTelegram } => CookProblems.Conflict(
                "customer_has_telegram", "This customer uses Telegram: they erase their data themselves, in the Mini App."),
            _ => TypedResults.NotFound(),
        };
    }
}
