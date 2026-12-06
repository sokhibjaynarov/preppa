using System.Globalization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Auth;

/// <summary>
/// A token issued for an admin is only as good as the <c>admin_users</c> row behind it: a removed admin or a changed role
/// ends the session on the next request instead of when the 8-hour token expires. The same goes for an admin acting as a
/// cook ("Oshpaz nomidan kirish", a Mini App token with <see cref="AuthClaims.Impersonation"/>): its session must still be
/// live with the admin's role unchanged (<see cref="ImpersonationSessions.FindLiveAsync"/>), or the request gets 401
/// <c>impersonation_ended</c>; a live session is kept for the request (<see cref="AuditActorExtensions.GetLiveImpersonation"/>).
/// Other Mini App tokens are not checked.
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

        var db = context.HttpContext.RequestServices.GetRequiredService<OshpazimDbContext>();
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
        if (context.AuthenticateFailure is not ImpersonationEndedException)
        {
            return;
        }

        context.HandleResponse();
        context.Response.Headers.WWWAuthenticate = JwtBearerDefaults.AuthenticationScheme;
        await Cooks.CookProblems.Problem(StatusCodes.Status401Unauthorized, "impersonation_ended", "The impersonation session has ended.")
            .ExecuteAsync(context.HttpContext);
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
}
