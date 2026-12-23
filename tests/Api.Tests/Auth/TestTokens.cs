using System.Globalization;
using System.Text.Json;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Preppa.Api.Tests.Auth;

/// <summary>
/// Hand-built tokens for cases the API never issues (other key, expired, unsigned, odd claims).
/// Claim names are literals on purpose: they are the token contract, independent of the API's constants.
/// </summary>
internal static class TestTokens
{
    // Base64 of "other-jwt-signing-key-not-ours!!" (32 bytes): a valid key that is not the API's.
    public const string OtherSigningKey = "b3RoZXItand0LXNpZ25pbmcta2V5LW5vdC1vdXJzISE=";

    // Nobody in the shared database has these ids, and no cook has that owner.
    public const long UserId = 900_000_101;
    public const long TelegramUserId = 5001;
    public const long CookId = 900_000_007;
    public const long BotId = 9;

    /// <summary>Mini App claims shaped like the API's own tokens.</summary>
    public static Dictionary<string, object> MiniAppClaims(params string[] roles) => new()
    {
        ["sub"] = UserId.ToString(CultureInfo.InvariantCulture),
        ["tg_id"] = TelegramUserId,
        ["role"] = roles,
        ["cook_id"] = CookId,
        ["bot_id"] = BotId,
    };

    public static string Sign(
        IDictionary<string, object> claims,
        string audience = "miniapp",
        string base64Key = TestSettings.JwtSigningKey,
        DateTimeOffset? issuedAt = null,
        TimeSpan? lifetime = null)
    {
        var iat = issuedAt ?? DateTimeOffset.UtcNow;
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = "preppa",
            Audience = audience,
            Claims = claims,
            IssuedAt = iat.UtcDateTime,
            NotBefore = iat.UtcDateTime,
            Expires = (iat + (lifetime ?? TimeSpan.FromHours(1))).UtcDateTime,
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Convert.FromBase64String(base64Key)),
                SecurityAlgorithms.HmacSha256),
        };

        return new JsonWebTokenHandler().CreateToken(descriptor);
    }

    /// <summary>A token with <c>"alg": "none"</c> and an empty signature, otherwise valid.</summary>
    public static string Unsigned(IDictionary<string, object> claims)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var payload = new Dictionary<string, object>(claims)
        {
            ["iss"] = "preppa",
            ["aud"] = "miniapp",
            ["iat"] = now,
            ["nbf"] = now,
            ["exp"] = now + 3600,
        };

        var header = Base64UrlEncoder.Encode("""{"alg":"none","typ":"JWT"}""");
        return $"{header}.{Base64UrlEncoder.Encode(JsonSerializer.Serialize(payload))}.";
    }
}
