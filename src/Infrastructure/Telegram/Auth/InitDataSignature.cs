using System.Buffers;
using System.Buffers.Text;
using System.Globalization;
using System.Text;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Math.EC.Rfc8032;

namespace Preppa.Infrastructure.Telegram.Auth;

/// <summary>
/// Telegram's own Ed25519 signature on <c>initData</c>: the <c>signature</c> field, base64url. The <c>hash</c> is made with
/// the bot's token, this one with a key only Telegram has. .NET 10 has no public Ed25519 API, hence BouncyCastle.
/// https://core.telegram.org/bots/webapps#validating-data-for-third-party-use
/// </summary>
internal static class InitDataSignature
{
    /// <summary>
    /// Returns null when the <c>signature</c> field is Telegram's for this bot, otherwise MissingSignature or BadSignature.
    /// The signed text: <c>&lt;bot id&gt;:WebAppData</c>, a newline, then every field except <c>hash</c> and <c>signature</c>.
    /// </summary>
    internal static TelegramAuthFailure? Verify(
        IReadOnlyDictionary<string, string> fields, long botId, byte[] telegramPublicKey)
    {
        if (!fields.TryGetValue("signature", out var encoded))
        {
            return TelegramAuthFailure.MissingSignature;
        }

        var signature = new byte[Ed25519.SignatureSize];
        if (Base64Url.DecodeFromChars(encoded, signature, out _, out var written) != OperationStatus.Done
            || written != signature.Length)
        {
            return TelegramAuthFailure.BadSignature;
        }

        var message = Encoding.UTF8.GetBytes(string.Create(
            CultureInfo.InvariantCulture,
            $"{botId}:WebAppData\n{WebAppSignature.DataCheckString(fields, "hash", "signature")}"));
        var verifier = new Ed25519Signer();
        verifier.Init(forSigning: false, new Ed25519PublicKeyParameters(telegramPublicKey));
        verifier.BlockUpdate(message, 0, message.Length);
        return verifier.VerifySignature(signature) ? null : TelegramAuthFailure.BadSignature;
    }
}
