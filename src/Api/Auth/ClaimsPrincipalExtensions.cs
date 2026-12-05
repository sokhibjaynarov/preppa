using System.Globalization;
using System.Security.Claims;
using Oshpazim.Domain.Platform;
using Oshpazim.Infrastructure.Audit;

namespace Oshpazim.Api.Auth;

/// <summary>
/// An admin acting as the cook ("Oshpaz nomidan kirish"), from the token's <see cref="AuthClaims.Impersonation"/> claims.
/// </summary>
/// <param name="SessionId"><c>impersonation_sessions.id</c>.</param>
/// <param name="AdminUserId">The admin's <c>users.id</c> (the token's subject), not <c>admin_users.id</c>.</param>
public sealed record ImpersonationClaim(long SessionId, long AdminUserId, bool CanWrite);

/// <summary>Typed access to API JWT claims. A missing claim is a bug (wrong policy on the endpoint), so it throws.</summary>
public static class ClaimsPrincipalExtensions
{
    public static long GetUserId(this ClaimsPrincipal principal) => principal.GetRequiredId(AuthClaims.Subject);

    public static long GetTelegramUserId(this ClaimsPrincipal principal) => principal.GetRequiredId(AuthClaims.TelegramUserId);

    /// <summary>Mini App tokens only.</summary>
    public static long GetCookId(this ClaimsPrincipal principal) => principal.GetRequiredId(AuthClaims.CookId);

    /// <summary>Mini App tokens only.</summary>
    public static long GetBotId(this ClaimsPrincipal principal) => principal.GetRequiredId(AuthClaims.BotId);

    /// <summary>The cook's read-only "customer view" session.</summary>
    public static bool IsPreview(this ClaimsPrincipal principal) =>
        string.Equals(principal.FindFirst(AuthClaims.Preview)?.Value, "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>The impersonation session behind a cook token, or null for the cook's own token.</summary>
    /// <exception cref="InvalidOperationException">The token has an impersonation claim that is not a session id.</exception>
    public static ImpersonationClaim? GetImpersonation(this ClaimsPrincipal principal) =>
        principal.HasClaim(claim => claim.Type == AuthClaims.Impersonation)
            ? new ImpersonationClaim(
                principal.GetRequiredId(AuthClaims.Impersonation),
                principal.GetUserId(),
                string.Equals(principal.FindFirst(AuthClaims.ImpersonationWrite)?.Value, "true", StringComparison.OrdinalIgnoreCase))
            : null;

    /// <summary>
    /// The actor of an audited cook panel change: the cook, or the owner acting as the cook (only owners get a writing
    /// session). Cook tokens only.
    /// </summary>
    /// <exception cref="InvalidOperationException">A read-only impersonation session: it must never reach a write.</exception>
    public static AuditActor GetAuditActor(this ClaimsPrincipal principal)
    {
        if (principal.GetImpersonation() is not { } impersonation)
        {
            return AuditActor.Cook(principal.GetUserId());
        }

        if (!impersonation.CanWrite)
        {
            throw new InvalidOperationException("A read-only impersonation session cannot write.");
        }

        return new AuditActor(AuditActorType.Owner, impersonation.AdminUserId, principal.GetCookId());
    }

    private static long GetRequiredId(this ClaimsPrincipal principal, string claimType) =>
        long.TryParse(principal.FindFirst(claimType)?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            ? id
            : throw new InvalidOperationException($"The principal has no valid '{claimType}' claim.");
}
