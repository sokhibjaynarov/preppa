using System.Security.Cryptography;
using System.Text;

namespace Oshpazim.Tests.Shared;

/// <summary>Independent re-implementation of Telegram's signing schemes for tests. Does not use production code.</summary>
public static class TelegramSigner
{
    /// <summary>Returns a query string with <c>hash</c> appended. The hash covers <paramref name="hashedFields"/> when given, otherwise <paramref name="fields"/>.</summary>
    public static string SignWebAppData(
        string botToken,
        IReadOnlyDictionary<string, string> fields,
        IReadOnlyDictionary<string, string>? hashedFields = null)
    {
        var secret = HMACSHA256.HashData(Encoding.UTF8.GetBytes("WebAppData"), Encoding.UTF8.GetBytes(botToken));
        var hash = Hex(HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes(DataCheckString(hashedFields ?? fields))));
        var parts = fields.Select(f => $"{Uri.EscapeDataString(f.Key)}={Uri.EscapeDataString(f.Value)}").ToList();
        parts.Add($"hash={hash}");
        return string.Join("&", parts);
    }

    public static Dictionary<string, string> SignLoginWidget(string botToken, IReadOnlyDictionary<string, string> fields)
    {
        var secret = SHA256.HashData(Encoding.UTF8.GetBytes(botToken));
        var hash = Hex(HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes(DataCheckString(fields))));
        return new Dictionary<string, string>(fields) { ["hash"] = hash };
    }

    private static string DataCheckString(IReadOnlyDictionary<string, string> fields) =>
        string.Join("\n", fields.Where(f => f.Key != "hash")
            .OrderBy(f => f.Key, StringComparer.Ordinal)
            .Select(f => $"{f.Key}={f.Value}"));

    private static string Hex(byte[] bytes) => Convert.ToHexString(bytes).ToLowerInvariant();
}
