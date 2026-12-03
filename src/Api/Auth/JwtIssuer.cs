using System.Globalization;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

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
