using System.Globalization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Api.Auth;

/// <summary>
/// A token issued for an admin is only as good as the <c>admin_users</c> row behind it: a removed admin or a changed role
/// ends the session on the next request instead of when the 8-hour token expires. The same goes for an admin acting as a
/// cook ("Oshpaz nomidan kirish", a Mini App token with <see cref="AuthClaims.Impersonation"/>): its session must still be
/// live with the admin's role unchanged (<see cref="ImpersonationSessions.FindLiveAsync"/>), or the request gets 401
/// <c>impersonation_ended</c>; a live session is kept for the request (<see cref="AuditActorExtensions.GetLiveImpersonation"/>).
/// A cook's own Mini App token and their "customer view" need the user to still own the cook (401
/// <c>cook_owner_changed</c> after "Egasini bo'shatish"), and a customer's needs a person who has not had their data erased
/// (401 <c>session_ended</c>).
/// </summary>
public static class AdminTokenRevalidation
{
    private const string AudienceClaim = "aud";

    /// <summary><see cref="JwtBearerEvents.OnTokenValidated"/> handler.</summary>
    public static async Task ValidateAsync(TokenValidatedContext context)
    {
        var principal = context.Principal;
        if (principal is null)
        {
            return;
        }

        if (principal.HasClaim(claim => claim.Type == AuthClaims.Impersonation))
        {
            await ValidateImpersonationAsync(context, principal);
            return;
        }

        if (principal.HasClaim(AudienceClaim, Audiences.MiniApp))
        {
            await (principal.HasClaim(AuthClaims.Role, Roles.Cook) || principal.IsPreview()
                ? ValidateCookOwnerAsync(context, principal)
                : ValidateCustomerAsync(context, principal));
            return;
        }

        if (!principal.HasClaim(AudienceClaim, Audiences.Admin))
        {
            return;
        }

        if (!long.TryParse(principal.FindFirst(AuthClaims.Subject)?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var userId)
            || !TryParseRole(principal.FindFirst(AuthClaims.Role)?.Value, out var role))
        {
            context.Fail("The admin token is no longer valid.");
            return;
        }

        var db = context.HttpContext.RequestServices.GetRequiredService<PreppaDbContext>();
        var stillAdmin = await db.AdminUsers
            .AsNoTracking()
            .AnyAsync(admin => admin.UserId == userId && admin.Role == role, context.HttpContext.RequestAborted);
        if (!stillAdmin)
        {
            context.Fail("The admin token is no longer valid.");
        }
    }

    /// <summary>
    /// <see cref="JwtBearerEvents.OnChallenge"/> handler: an ended impersonation session answers 401 with the code
    /// <c>impersonation_ended</c>, so the Mini App can say "Sessiya tugadi"; every other 401 stays as it was.
    /// </summary>
    public static async Task ChallengeAsync(JwtBearerChallengeContext context)
    {
        var (code, title) = context.AuthenticateFailure switch
        {
            ImpersonationEndedException => ("impersonation_ended", "The impersonation session has ended."),
            CookOwnerChangedException => ("cook_owner_changed", "The user no longer owns this cook."),
            CustomerForgottenException => ("session_ended", "The customer's data was erased; sign in again."),
            _ => (null, null),
        };
        if (code is null)
        {
            return;
        }

        context.HandleResponse();
        context.Response.Headers.WWWAuthenticate = JwtBearerDefaults.AuthenticationScheme;
        await Cooks.CookProblems.Problem(StatusCodes.Status401Unauthorized, code, title!).ExecuteAsync(context.HttpContext);
    }

    /// <summary>
    /// The cook's own Mini App token (<c>cook</c> role) and their "customer view" (<c>preview</c>) carry the cook they
    /// owned at login: every request checks they still own it (spec §13a.6), so "Egasini bo'shatish" ends them at once
    /// (401 <c>cook_owner_changed</c>; the Mini App signs in again and gets what the person is now).
    /// </summary>
    private static async Task ValidateCookOwnerAsync(TokenValidatedContext context, System.Security.Claims.ClaimsPrincipal principal)
    {
        if (!long.TryParse(principal.FindFirst(AuthClaims.Subject)?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var userId)
            || !long.TryParse(principal.FindFirst(AuthClaims.CookId)?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var cookId))
        {
            context.Fail(new CookOwnerChangedException());
            return;
        }

        var db = context.HttpContext.RequestServices.GetRequiredService<PreppaDbContext>();
        var owns = await db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .AnyAsync(cook => cook.Id == cookId && cook.OwnerUserId == userId, context.HttpContext.RequestAborted);
        if (!owns)
        {
            context.Fail(new CookOwnerChangedException());
        }
    }

    /// <summary>
    /// A customer's token outlives an erasure of their data by hours, on every phone the Mini App is open on. Nothing may be
    /// read or made for the blanked row: here, before any endpoint. Opened again, the Mini App signs in as somebody new.
    /// </summary>
    private static async Task ValidateCustomerAsync(TokenValidatedContext context, System.Security.Claims.ClaimsPrincipal principal)
    {
        var db = context.HttpContext.RequestServices.GetRequiredService<PreppaDbContext>();
        if (!long.TryParse(principal.FindFirst(AuthClaims.Subject)?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var userId)
            || await db.Users.IgnoreQueryFilters([TenantFilter.Name])
                .AnyAsync(user => user.Id == userId && user.DeletedAt != null, context.HttpContext.RequestAborted))
        {
            context.Fail(new CustomerForgottenException());
        }
    }

    private static async Task ValidateImpersonationAsync(TokenValidatedContext context, System.Security.Claims.ClaimsPrincipal principal)
    {
        var live = principal.HasClaim(AudienceClaim, Audiences.MiniApp)
            && long.TryParse(principal.FindFirst(AuthClaims.Subject)?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var userId)
            && long.TryParse(principal.FindFirst(AuthClaims.Impersonation)?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var sessionId)
            && TryParseRole(principal.FindFirst(AuthClaims.ImpersonationRole)?.Value, out var role)
                ? await context.HttpContext.RequestServices.GetRequiredService<ImpersonationSessions>()
                    .FindLiveAsync(sessionId, userId, role, context.HttpContext.RequestAborted)
                : null;
        if (live is null)
        {
            context.Fail(new ImpersonationEndedException());
            return;
        }

        context.HttpContext.SetLiveImpersonation(live);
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

    /// <summary>The authentication failure of a token whose impersonation session is over.</summary>
    private sealed class ImpersonationEndedException() : Exception("The impersonation session has ended.");

    /// <summary>The authentication failure of a cook token whose user no longer owns the cook.</summary>
    private sealed class CookOwnerChangedException() : Exception("The user no longer owns this cook.");

    /// <summary>The authentication failure of a customer token whose user had their data erased.</summary>
    private sealed class CustomerForgottenException() : Exception("The customer's data was erased.");
}
