using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;

namespace Preppa.Tests.Shared;

/// <summary>Independent re-implementation of Telegram's signing schemes for tests. Does not use production code.</summary>
public static class TelegramSigner
{
    /// <summary>Stands in for the Ed25519 key only Telegram has; test hosts trust its public half.</summary>
    private static readonly byte[] TelegramPrivateKey = SHA256.HashData("preppa tests: Telegram's initData key"u8);

    /// <summary>Hex, the value of <c>Telegram:InitDataPublicKey</c> in every test host.</summary>
    public static string InitDataPublicKey { get; } =
        Hex(new Ed25519PrivateKeyParameters(TelegramPrivateKey).GeneratePublicKey().GetEncoded());

    /// <summary>
    /// Returns a query string signed both ways, as Telegram does: Telegram's own <c>signature</c> first, then the bot's
    /// <c>hash</c> over every field, <c>signature</c> included.
    /// </summary>
    /// <param name="fields">A <c>signature</c> in here is sent as it is, instead of Telegram's.</param>
    /// <param name="hashedFields">What the <c>hash</c> covers instead, exactly.</param>
    /// <param name="withSignature">False: no <c>signature</c> is added.</param>
    public static string SignWebAppData(
        string botToken,
        IReadOnlyDictionary<string, string> fields,
        IReadOnlyDictionary<string, string>? hashedFields = null,
        bool withSignature = true)
    {
        var sent = new Dictionary<string, string>(fields);
        if (withSignature && !sent.ContainsKey("signature"))
        {
            sent["signature"] = TelegramSignature(BotIdOf(botToken), fields);
        }

        var secret = HMACSHA256.HashData(Encoding.UTF8.GetBytes("WebAppData"), Encoding.UTF8.GetBytes(botToken));
        var hash = Hex(HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes(DataCheckString(hashedFields ?? sent))));
        var parts = sent.Select(f => $"{Uri.EscapeDataString(f.Key)}={Uri.EscapeDataString(f.Value)}").ToList();
        parts.Add($"hash={hash}");
        return string.Join("&", parts);
    }

    /// <summary>
    /// The <c>signature</c> field: Ed25519 over <c>&lt;bot id&gt;:WebAppData</c>, a newline and the sorted fields without
    /// <c>hash</c> and <c>signature</c>. <paramref name="privateKey"/>: someone else's key instead of Telegram's.
    /// </summary>
    public static string TelegramSignature(string botId, IReadOnlyDictionary<string, string> fields, byte[]? privateKey = null)
    {
        var signedFields = fields.Where(f => f.Key != "signature").ToDictionary();
        var message = Encoding.UTF8.GetBytes($"{botId}:WebAppData\n{DataCheckString(signedFields)}");
        var signer = new Ed25519Signer();
        signer.Init(forSigning: true, new Ed25519PrivateKeyParameters(privateKey ?? TelegramPrivateKey));
        signer.BlockUpdate(message, 0, message.Length);
        return Base64Url.EncodeToString(signer.GenerateSignature());
    }

    public static Dictionary<string, string> SignLoginWidget(string botToken, IReadOnlyDictionary<string, string> fields)
    {
        var secret = SHA256.HashData(Encoding.UTF8.GetBytes(botToken));
        var hash = Hex(HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes(DataCheckString(fields))));
        return new Dictionary<string, string>(fields) { ["hash"] = hash };
    }

    private static string BotIdOf(string botToken) => botToken.Split(':')[0];

    private static string DataCheckString(IReadOnlyDictionary<string, string> fields) =>
        string.Join("\n", fields.Where(f => f.Key != "hash")
            .OrderBy(f => f.Key, StringComparer.Ordinal)
            .Select(f => $"{f.Key}={f.Value}"));

    private static string Hex(byte[] bytes) => Convert.ToHexString(bytes).ToLowerInvariant();
}
