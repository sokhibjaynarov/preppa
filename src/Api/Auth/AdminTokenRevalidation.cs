using System.Globalization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Auth;

/// <summary>
/// An admin token is only as good as the <c>admin_users</c> row behind it: a removed admin or a changed role
/// ends the session on the next request instead of when the 8-hour token expires. Mini App tokens are not checked.
/// </summary>
public static class AdminTokenRevalidation
{
    private const string AudienceClaim = "aud";

    /// <summary><see cref="JwtBearerEvents.OnTokenValidated"/> handler.</summary>
    public static async Task ValidateAsync(TokenValidatedContext context)
    {
        var principal = context.Principal;
        if (principal is null || !principal.HasClaim(AudienceClaim, Audiences.Admin))
        {
            return;
        }

        if (!long.TryParse(principal.FindFirst(AuthClaims.Subject)?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var userId)
            || !TryParseRole(principal.FindFirst(AuthClaims.Role)?.Value, out var role))
        {
            context.Fail("The admin token is no longer valid.");
            return;
        }

        var db = context.HttpContext.RequestServices.GetRequiredService<OshpazimDbContext>();
        var stillAdmin = await db.AdminUsers
            .AsNoTracking()
            .AnyAsync(admin => admin.UserId == userId && admin.Role == role, context.HttpContext.RequestAborted);
        if (!stillAdmin)
        {
            context.Fail("The admin token is no longer valid.");
        }
    }

    internal static bool TryParseRole(string? claim, out AdminRole role)
    {
        switch (claim)
        {
            case Roles.Owner:
                role = AdminRole.Owner;
                return true;
            case Roles.Support:
                role = AdminRole.Support;
                return true;
            default:
                role = default;
                return false;
        }
    }

    internal static string ToClaim(AdminRole role) => role switch
    {
        AdminRole.Owner => Roles.Owner,
        AdminRole.Support => Roles.Support,
        _ => throw new ArgumentOutOfRangeException(nameof(role)),
    };
}
