using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace Preppa.Infrastructure.Telegram.Auth;

/// <summary>Shared parsing and HMAC checking for Telegram signed payloads (Mini App initData, Login Widget).</summary>
internal static class WebAppSignature
{
    internal const int MaxInputLength = 10 * 1024;
    internal static readonly TimeSpan FutureTolerance = TimeSpan.FromMinutes(5);

    private const int HashHexLength = 64;

    /// <summary>Splits on <c>&amp;</c> and the first <c>=</c>, form-decodes keys and values. Duplicate keys are rejected.</summary>
    internal static Dictionary<string, string>? Parse(string input)
    {
        if (string.IsNullOrEmpty(input) || input.Length > MaxInputLength)
        {
            return null;
        }

        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var segment in input.Split('&'))
        {
            var eq = segment.IndexOf('=');
            if (eq <= 0)
            {
                return null;
            }

            var key = WebUtility.UrlDecode(segment[..eq]);
            var value = WebUtility.UrlDecode(segment[(eq + 1)..]);
            if (!fields.TryAdd(key, value))
            {
                return null;
            }
        }

        return fields;
    }

    /// <summary><c>secret = HMAC_SHA256(key: "WebAppData", message: botToken)</c>.</summary>
    internal static byte[] WebAppSecret(string botToken) =>
        HMACSHA256.HashData(Encoding.UTF8.GetBytes("WebAppData"), Encoding.UTF8.GetBytes(botToken));

    /// <summary>Legacy Login Widget: <c>secret = SHA256(botToken)</c>.</summary>
    internal static byte[] LoginWidgetSecret(string botToken) =>
        SHA256.HashData(Encoding.UTF8.GetBytes(botToken));

    /// <summary>Returns null when the <c>hash</c> field matches, otherwise MissingHash or BadHash.</summary>
    internal static TelegramAuthFailure? Verify(IReadOnlyDictionary<string, string> fields, byte[] secret)
    {
        if (!fields.TryGetValue("hash", out var hashHex))
        {
            return TelegramAuthFailure.MissingHash;
        }

        if (hashHex.Length != HashHexLength || !hashHex.All(Uri.IsHexDigit))
        {
            return TelegramAuthFailure.BadHash;
        }

        var expected = Convert.FromHexString(hashHex);
        var actual = HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes(DataCheckString(fields, "hash")));
        return CryptographicOperations.FixedTimeEquals(actual, expected) ? null : TelegramAuthFailure.BadHash;
    }

    /// <summary>Every field except <paramref name="excluded"/>, ordinal-sorted by key, <c>key=value</c> joined with newline.</summary>
    internal static string DataCheckString(IReadOnlyDictionary<string, string> fields, params string[] excluded) =>
        string.Join('\n', fields
            .Where(f => !excluded.Contains(f.Key, StringComparer.Ordinal))
            .OrderBy(f => f.Key, StringComparer.Ordinal)
            .Select(f => $"{f.Key}={f.Value}"));

    /// <summary>Null when fine; Malformed when missing/unparseable; Expired or FromFuture otherwise.</summary>
    internal static TelegramAuthFailure? CheckAuthDate(
        IReadOnlyDictionary<string, string> fields, DateTimeOffset now, TimeSpan maxAge)
    {
        if (!fields.TryGetValue("auth_date", out var raw)
            || !long.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            || seconds > DateTimeOffset.MaxValue.ToUnixTimeSeconds())
        {
            return TelegramAuthFailure.Malformed;
        }

        var authDate = DateTimeOffset.FromUnixTimeSeconds(seconds);
        if (authDate - now > FutureTolerance)
        {
            return TelegramAuthFailure.FromFuture;
        }

        return now - authDate > maxAge ? TelegramAuthFailure.Expired : null;
    }
}
