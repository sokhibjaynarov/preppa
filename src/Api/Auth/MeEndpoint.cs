using System.Security.Claims;

namespace Oshpazim.Api.Auth;

/// <summary>
/// The signed-in user as the token describes them. <see cref="CookId"/> and <see cref="BotId"/> are null for admin tokens;
/// <see cref="TelegramUserId"/> is null only for an impersonation token of an admin without a Telegram id.
/// </summary>
public sealed record MeResponse(long UserId, long? TelegramUserId, IReadOnlyList<string> Roles, long? CookId, long? BotId);

public static class MeEndpoint
{
    /// <summary><c>GET /api/me</c>: any valid token (fallback policy).</summary>
    public static IEndpointRouteBuilder MapMeEndpoint(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/me", (ClaimsPrincipal user) => new MeResponse(
            user.GetUserId(),
            user.HasClaim(claim => claim.Type == AuthClaims.TelegramUserId) ? user.GetTelegramUserId() : null,
            user.FindAll(AuthClaims.Role).Select(claim => claim.Value).ToArray(),
            user.HasClaim(claim => claim.Type == AuthClaims.CookId) ? user.GetCookId() : null,
            user.HasClaim(claim => claim.Type == AuthClaims.BotId) ? user.GetBotId() : null));

        return endpoints;
    }
}
