using Microsoft.IdentityModel.Tokens;

namespace Oshpazim.Api.Auth;

public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    /// <summary>Startup validation message. Names the setting only: the value is a secret.</summary>
    public const string InvalidSigningKeyMessage = "Auth:JwtSigningKey must be base64 of at least 32 bytes.";

    private const int MinimumSigningKeyBytes = 32;

    /// <summary>Base64 of the HS256 key that signs and validates every API JWT. A secret: never log it.</summary>
    public string JwtSigningKey { get; set; } = "";

    public string Issuer { get; set; } = "oshpazim";

    /// <summary>SPEC "Kirish": the Mini App gets a 12-hour JWT.</summary>
    public TimeSpan MiniAppTokenLifetime { get; set; } = TimeSpan.FromHours(12);

    /// <summary>SPEC "Kirish": the admin panel gets an 8-hour JWT.</summary>
    public TimeSpan AdminTokenLifetime { get; set; } = TimeSpan.FromHours(8);

    /// <summary>SPEC "Kirish": <c>initData</c> older than 24 hours is rejected.</summary>
    public TimeSpan InitDataMaxAge { get; set; } = TimeSpan.FromHours(24);

    /// <summary>
    /// Admin panel Login Widget data older than 10 minutes is rejected: the widget signs in right after the
    /// Telegram confirmation, so a replayed widget payload stays usable only briefly.
    /// </summary>
    public TimeSpan LoginWidgetMaxAge { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Telegram ID that becomes the first owner while <c>admin_users</c> has no owner.
    /// Ignored once an owner exists; empty (null) disables the bootstrap.
    /// </summary>
    public long? BootstrapOwnerTelegramId { get; set; }

    internal bool HasValidSigningKey => TryDecodeSigningKey(JwtSigningKey) is not null;

    internal SymmetricSecurityKey CreateSigningKey() =>
        new(TryDecodeSigningKey(JwtSigningKey) ?? throw new InvalidOperationException(InvalidSigningKeyMessage));

    /// <summary>The key bytes, or null when the value is not base64 of at least 32 bytes.</summary>
    private static byte[]? TryDecodeSigningKey(string? base64)
    {
        if (string.IsNullOrWhiteSpace(base64))
        {
            return null;
        }

        var buffer = new byte[base64.Length];
        return Convert.TryFromBase64String(base64, buffer, out var written) && written >= MinimumSigningKeyBytes
            ? buffer[..written]
            : null;
    }
}
