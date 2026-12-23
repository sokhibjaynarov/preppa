using System.Buffers;
using System.Text.RegularExpressions;
using Org.BouncyCastle.Math.EC.Rfc8032;

namespace Preppa.Infrastructure.Telegram;

internal static partial class TelegramOptionsValidator
{
    private const int KeySize = 32;

    [GeneratedRegex(@"^[0-9]+:[A-Za-z0-9_-]+\z")]
    private static partial Regex PlatformBotTokenPattern();

    /// <summary>Returns the key bytes, or null when the value is not base64 of exactly 32 bytes.</summary>
    public static byte[]? TryDecodeKey(string? base64)
    {
        if (string.IsNullOrWhiteSpace(base64))
        {
            return null;
        }

        var buffer = new byte[KeySize + 3];
        return Convert.TryFromBase64String(base64, buffer, out var written) && written == KeySize
            ? buffer[..KeySize]
            : null;
    }

    public static bool IsValidPlatformBotToken(string? token) =>
        token is not null && PlatformBotTokenPattern().IsMatch(token);

    /// <summary>The hex of a valid Ed25519 public key (32 bytes).</summary>
    public static bool IsEd25519PublicKey(string? hex)
    {
        var key = new byte[Ed25519.PublicKeySize];
        return hex is not null
            && Convert.FromHexString(hex, key, out _, out var written) == OperationStatus.Done
            && written == key.Length
            && Ed25519.ValidatePublicKeyFull(key, 0);
    }

    /// <summary>Empty (feature off), or an absolute https URL without query or fragment.</summary>
    public static bool IsEmptyOrHttpsUrl(string? value) =>
        string.IsNullOrEmpty(value)
        || (Uri.TryCreate(value, UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps
            && string.IsNullOrEmpty(uri.Query)
            && string.IsNullOrEmpty(uri.Fragment));

    /// <summary>The landing's own page: the other languages and the terms are found from its address.</summary>
    public static bool IsEmptyOrPrivacyPage(string? value) =>
        string.IsNullOrEmpty(value)
        || (IsEmptyOrHttpsUrl(value) && new Uri(value).AbsolutePath.TrimEnd('/') == "/privacy");
}
