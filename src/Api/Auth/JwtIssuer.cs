using System.Globalization;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Oshpazim.Domain.Users;

namespace Oshpazim.Api.Auth;

/// <summary>A signed JWT and the moment it stops being accepted (its <c>exp</c>).</summary>
public sealed record IssuedToken(string Token, DateTimeOffset ExpiresAt);

/// <summary>Issues the API's HS256 JWTs. Callers authenticate the user first; this only signs.</summary>
public sealed class JwtIssuer(IOptions<AuthOptions> options, TimeProvider timeProvider)
{
    private readonly AuthOptions _options = options.Value;
    private readonly JsonWebTokenHandler _handler = new();
    private readonly SigningCredentials _credentials =
        new(options.Value.CreateSigningKey(), SecurityAlgorithms.HmacSha256);

    /// <summary>A Mini App token: the user in cook <paramref name="cookId"/>'s app, opened from bot <paramref name="botId"/>.</summary>
    /// <exception cref="ArgumentException"><paramref name="roles"/> is empty or has a role other than customer or cook.</exception>
    public IssuedToken IssueMiniApp(long userId, long telegramUserId, long cookId, long botId, IReadOnlyCollection<string> roles)
    {
        if (roles.Count == 0 || roles.Any(role => role is not (Roles.Customer or Roles.Cook)))
        {
            throw new ArgumentException("A Mini App token carries only the customer and cook roles.", nameof(roles));
        }

        var claims = Claims(userId, telegramUserId);
        claims[AuthClaims.Role] = roles.Distinct(StringComparer.Ordinal).ToArray();
        claims[AuthClaims.CookId] = cookId;
        claims[AuthClaims.BotId] = botId;

        return Issue(Audiences.MiniApp, _options.MiniAppTokenLifetime, claims);
    }

    /// <summary>
    /// The cook's read-only "customer view" session in their own app: the customer role plus <see cref="AuthClaims.Preview"/>,
    /// never the cook role, and it ends no later than <paramref name="notAfter"/> (the cook's own token).
    /// </summary>
    public IssuedToken IssueMiniAppPreview(long userId, long telegramUserId, long cookId, long botId, DateTimeOffset notAfter)
    {
        var claims = Claims(userId, telegramUserId);
        claims[AuthClaims.Role] = new[] { Roles.Customer };
        claims[AuthClaims.CookId] = cookId;
        claims[AuthClaims.BotId] = botId;
        claims[AuthClaims.Preview] = true;

        var now = DateTimeOffset.FromUnixTimeSeconds(timeProvider.GetUtcNow().ToUnixTimeSeconds());
        var lifetime = notAfter - now < _options.MiniAppTokenLifetime ? notAfter - now : _options.MiniAppTokenLifetime;
        return Issue(Audiences.MiniApp, lifetime > TimeSpan.Zero ? lifetime : TimeSpan.FromSeconds(1), claims);
    }

    /// <summary>
    /// "Oshpaz nomidan kirish": a cook token for admin <paramref name="userId"/> (<c>users.id</c>, role
    /// <paramref name="adminRole"/> now) in cook <paramref name="cookId"/>'s panel, carrying impersonation session
    /// <paramref name="sessionId"/>. It ends at the session's end, <paramref name="notAfter"/> (whole seconds). No
    /// <c>tg_id</c> when the admin has no Telegram id and no <c>bot_id</c> when the cook has no bot: nothing takes their place.
    /// </summary>
    public IssuedToken IssueImpersonation(
        long userId,
        long? telegramUserId,
        AdminRole adminRole,
        long cookId,
        long? botId,
        long sessionId,
        bool canWrite,
        DateTimeOffset notAfter)
    {
        var claims = new Dictionary<string, object>
        {
            [AuthClaims.Subject] = userId.ToString(CultureInfo.InvariantCulture),
            [AuthClaims.Role] = new[] { Roles.Cook },
            [AuthClaims.CookId] = cookId,
            [AuthClaims.Impersonation] = sessionId,
            [AuthClaims.ImpersonationWrite] = canWrite,
            [AuthClaims.ImpersonationRole] = AdminTokenRevalidation.ToClaim(adminRole),
        };
        if (telegramUserId is long telegramId)
        {
            claims[AuthClaims.TelegramUserId] = telegramId;
        }

        if (botId is long bot)
        {
            claims[AuthClaims.BotId] = bot;
        }

        var now = DateTimeOffset.FromUnixTimeSeconds(timeProvider.GetUtcNow().ToUnixTimeSeconds());
        var lifetime = DateTimeOffset.FromUnixTimeSeconds(notAfter.ToUnixTimeSeconds()) - now;
        return Issue(Audiences.MiniApp, lifetime > TimeSpan.Zero ? lifetime : TimeSpan.FromSeconds(1), claims);
    }

    /// <summary>An admin panel token for an <c>admin_users</c> member.</summary>
    /// <exception cref="ArgumentException"><paramref name="role"/> is neither owner nor support.</exception>
    public IssuedToken IssueAdmin(long userId, long telegramUserId, string role)
    {
        if (role is not (Roles.Owner or Roles.Support))
        {
            throw new ArgumentException("An admin token carries only the owner or support role.", nameof(role));
        }

        var claims = Claims(userId, telegramUserId);
        claims[AuthClaims.Role] = role;

        return Issue(Audiences.Admin, _options.AdminTokenLifetime, claims);
    }

    /// <summary>
    /// The owner's Hangfire dashboard session (an HttpOnly cookie, not a bearer token): its own audience, so it never
    /// passes as an admin or Mini App token, and the bearer handler never accepts it.
    /// </summary>
    public IssuedToken IssueHangfire(long userId, long telegramUserId, TimeSpan lifetime)
    {
        var claims = Claims(userId, telegramUserId);
        claims[AuthClaims.Role] = Roles.Owner;
        return Issue(Audiences.Hangfire, lifetime, claims);
    }

    private static Dictionary<string, object> Claims(long userId, long telegramUserId) => new()
    {
        [AuthClaims.Subject] = userId.ToString(CultureInfo.InvariantCulture),
        [AuthClaims.TelegramUserId] = telegramUserId,
    };

    private IssuedToken Issue(string audience, TimeSpan lifetime, Dictionary<string, object> claims)
    {
        // JWT times are whole seconds; truncate first so ExpiresAt equals the exp claim exactly.
        var issuedAt = DateTimeOffset.FromUnixTimeSeconds(timeProvider.GetUtcNow().ToUnixTimeSeconds());
        var expiresAt = issuedAt + lifetime;

        var token = _handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = _options.Issuer,
            Audience = audience,
            Claims = claims,
            IssuedAt = issuedAt.UtcDateTime,
            NotBefore = issuedAt.UtcDateTime,
            Expires = expiresAt.UtcDateTime,
            SigningCredentials = _credentials,
        });

        return new IssuedToken(token, expiresAt);
    }
}
