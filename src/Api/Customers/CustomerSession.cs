using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Auth;
using Oshpazim.Domain.Cooks;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Customers;

/// <summary>
/// The session customer of a <c>/api/customer</c> request (tenant set by <see cref="TenantEndpointExtensions.RequireCustomerTenant"/>).
/// Customer endpoints scope every query to this profile explicitly; the customer query filter
/// (<c>CustomerFilter</c>) is the second line, for a query that forgets.
/// </summary>
internal static class CustomerSession
{
    /// <summary>The session user's profile at the session cook, or null before onboarding (and always for the cook).</summary>
    public static Task<CookCustomer?> ProfileAsync(OshpazimDbContext db, ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        var userId = user.GetUserId();
        return db.CookCustomers.FirstOrDefaultAsync(profile => profile.UserId == userId, cancellationToken);
    }

    /// <summary>The cook's read-only "customer view" session (writes are refused by <see cref="TenantEndpointExtensions.RequireCustomerTenant"/>).</summary>
    public static bool IsPreview(ClaimsPrincipal user) => user.IsPreview();
}
