using System.Globalization;
using System.Security.Claims;
using Hangfire;
using Hangfire.Dashboard;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Oshpazim.Api.Auth;
using Oshpazim.Api.Deadlines;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Admin;

/// <summary>
/// The Hangfire dashboard (SPEC "Texnik monitoring": owner only) at <c>/api/admin/hangfire</c>, under <c>/api</c> so
/// the admin domain's Caddy proxy reaches it. A browser page cannot send the panel's bearer token, so the owner first
/// calls <c>POST /api/admin/hangfire-session</c>: it sets a 15-minute HttpOnly cookie (Secure, SameSite=Strict, path
/// <c>/api/admin/hangfire</c> only) holding a token of its own audience. Each dashboard request checks the cookie and
/// that its user is still an owner in <c>admin_users</c>.
/// </summary>
public static class HangfireDashboard
{
    public const string Path = "/api/admin/hangfire";
    public const string CookieName = "oshpazim_hangfire";
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    private static readonly TimeSpan ClockSkew = TimeSpan.FromSeconds(30);

    public static IEndpointRouteBuilder MapHangfireSessionEndpoint(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/admin/hangfire-session", CreateSession).RequireAuthorization(Policies.Owner);
        return endpoints;
    }

    /// <summary>
    /// Serves the dashboard when Hangfire runs in this process (not in API tests). It is an endpoint that opts out of
    /// the bearer fallback policy (a browser page sends no bearer token): its only gate is the owner cookie, checked by
    /// <see cref="OwnerCookieAuthorization"/> on every dashboard request.
    /// </summary>
    public static WebApplication MapOwnerHangfireDashboard(this WebApplication app)
    {
        if (app.Services.GetRequiredService<IOptions<JobsOptions>>().Value.Enabled)
        {
            app.MapHangfireDashboard(Path, new DashboardOptions
            {
                AsyncAuthorization = [new OwnerCookieAuthorization()],
                DashboardTitle = "Oshpazim jobs",
                DisplayStorageConnectionString = false,
                AppPath = null,
            }).AllowAnonymous();
        }

        return app;
    }

    private static NoContent CreateSession(ClaimsPrincipal user, JwtIssuer issuer, HttpContext context)
    {
        var token = issuer.IssueHangfire(user.GetUserId(), user.GetTelegramUserId(), Lifetime);
        context.Response.Cookies.Append(CookieName, token.Token, new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Strict,
            Path = Path,
            Expires = token.ExpiresAt,
            MaxAge = Lifetime,
            IsEssential = true,
        });
        return TypedResults.NoContent();
    }

    /// <summary>True when the request carries a valid dashboard cookie of a user who is still an owner.</summary>
    public static async Task<bool> IsOwnerAsync(HttpContext context)
    {
        if (!context.Request.Cookies.TryGetValue(CookieName, out var token) || string.IsNullOrEmpty(token))
        {
            return false;
        }

        var services = context.RequestServices;
        var auth = services.GetRequiredService<IOptions<AuthOptions>>().Value;
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token, new TokenValidationParameters
        {
            ValidIssuer = auth.Issuer,
            ValidAudience = Audiences.Hangfire,
            IssuerSigningKey = auth.CreateSigningKey(),
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ClockSkew = ClockSkew,
            RoleClaimType = AuthClaims.Role,
            LifetimeValidator = (notBefore, expires, _, parameters) =>
            {
                var now = services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
                return expires is { } end && now <= end + parameters.ClockSkew && (notBefore is null || now >= notBefore - parameters.ClockSkew);
            },
        });
        if (!result.IsValid
            || !result.ClaimsIdentity.HasClaim(AuthClaims.Role, Roles.Owner)
            || !long.TryParse(result.ClaimsIdentity.FindFirst(AuthClaims.Subject)?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var userId))
        {
            return false;
        }

        var db = services.GetRequiredService<OshpazimDbContext>();
        return await db.AdminUsers.AsNoTracking()
            .AnyAsync(admin => admin.UserId == userId && admin.Role == AdminRole.Owner, context.RequestAborted);
    }

    private sealed class OwnerCookieAuthorization : IDashboardAsyncAuthorizationFilter
    {
        public Task<bool> AuthorizeAsync(DashboardContext context) => IsOwnerAsync(context.GetHttpContext());
    }
}
