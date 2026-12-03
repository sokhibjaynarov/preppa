using System.Globalization;
using System.Security.Claims;

namespace Oshpazim.Api.Auth;

/// <summary>Typed access to API JWT claims. A missing claim is a bug (wrong policy on the endpoint), so it throws.</summary>
public static class ClaimsPrincipalExtensions
{
    public static long GetUserId(this ClaimsPrincipal principal) => principal.GetRequiredId(AuthClaims.Subject);

    public static long GetTelegramUserId(this ClaimsPrincipal principal) => principal.GetRequiredId(AuthClaims.TelegramUserId);

    /// <summary>Mini App tokens only.</summary>
    public static long GetCookId(this ClaimsPrincipal principal) => principal.GetRequiredId(AuthClaims.CookId);

    /// <summary>Mini App tokens only.</summary>
    public static long GetBotId(this ClaimsPrincipal principal) => principal.GetRequiredId(AuthClaims.BotId);

    private static long GetRequiredId(this ClaimsPrincipal principal, string claimType) =>
        long.TryParse(principal.FindFirst(claimType)?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            ? id
            : throw new InvalidOperationException($"The principal has no valid '{claimType}' claim.");
}
