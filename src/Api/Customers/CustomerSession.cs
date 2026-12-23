using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Auth;
using Preppa.Api.Cooks;
using Preppa.Domain.Cooks;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Api.Customers;

/// <summary>
/// The session customer of a <c>/api/customer</c> request (tenant set by <see cref="TenantEndpointExtensions.RequireCustomerTenant"/>).
/// Customer endpoints scope every query to this profile explicitly; the customer query filter
/// (<c>CustomerFilter</c>) is the second line, for a query that forgets.
/// </summary>
internal static class CustomerSession
{
    /// <summary>The session user's profile at the session cook, or null before onboarding (and always for the cook).</summary>
    public static Task<CookCustomer?> ProfileAsync(PreppaDbContext db, ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        var userId = user.GetUserId();
        return db.CookCustomers.FirstOrDefaultAsync(profile => profile.UserId == userId, cancellationToken);
    }

    /// <summary>The cook's read-only "customer view" session (writes are refused by <see cref="TenantEndpointExtensions.RequireCustomerTenant"/>).</summary>
    public static bool IsPreview(ClaimsPrincipal user) => user.IsPreview();

    /// <summary>
    /// The person had their data erased while this request was on its way: the same answer as their next request gets
    /// (<see cref="AdminTokenRevalidation"/>). Somebody whose own row stays gets it only here, and it says the same to them:
    /// what they were writing about is gone, and they begin again.
    /// </summary>
    public static ProblemHttpResult Ended() =>
        CookProblems.Problem(StatusCodes.Status401Unauthorized, "session_ended", "The customer's data was erased; sign in again.");
}
