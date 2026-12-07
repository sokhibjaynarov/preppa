using System.Text.RegularExpressions;
using Oshpazim.Infrastructure.Telegram;

namespace Oshpazim.Infrastructure.Receipts;

/// <summary>
/// Card payment receipts (SPEC "Karta cheki", step 16): a private R2 bucket of their own (same R2 account and token as the
/// photos), objects encrypted with AES-256-GCM. All empty: receipts are not configured and uploads answer 503
/// <c>receipts_unavailable</c>. Otherwise the bucket and a valid key are required. Keys live only in <c>.env</c>: never log them.
/// </summary>
public sealed partial class ReceiptOptions
{
    public const string SectionName = "Receipts";

    /// <summary>The private bucket (<c>R2_RECEIPTS_BUCKET</c>), never the public photos bucket, never served by URL.</summary>
    public string Bucket { get; set; } = "";

    /// <summary>Base64 of 32 random bytes (<c>RECEIPTS_ENCRYPTION_KEY</c>). A secret.</summary>
    public string EncryptionKey { get; set; } = "";

    /// <summary>The current key's id, written into every object (<c>RECEIPTS_ENCRYPTION_KEY_ID</c>), "1" by default.</summary>
    public string EncryptionKeyId { get; set; } = "1";

    /// <summary>Older keys that still decrypt (rotation): <c>id:base64,id:base64</c> (<c>RECEIPTS_PREVIOUS_ENCRYPTION_KEYS</c>). Secrets.</summary>
    public string PreviousEncryptionKeys { get; set; } = "";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Bucket) || !string.IsNullOrWhiteSpace(EncryptionKey)
        || !string.IsNullOrWhiteSpace(PreviousEncryptionKeys);

    /// <summary>Every key by id (current first), or null when any of them is malformed. The message never carries a key.</summary>
    internal IReadOnlyDictionary<string, byte[]>? TryReadKeys(out string? problem)
    {
        var keys = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        if (!KeyIdPattern().IsMatch(EncryptionKeyId))
        {
            problem = "Receipts:EncryptionKeyId must be 1-32 letters, digits, '.', '_' or '-'.";
            return null;
        }

        if (TelegramOptionsValidator.TryDecodeKey(EncryptionKey) is not { } current)
        {
            problem = "Receipts:EncryptionKey must be base64 of exactly 32 bytes.";
            return null;
        }

        keys[EncryptionKeyId] = current;
        foreach (var entry in PreviousEncryptionKeys.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var separator = entry.IndexOf(':', StringComparison.Ordinal);
            var id = separator > 0 ? entry[..separator] : "";
            if (!KeyIdPattern().IsMatch(id) || TelegramOptionsValidator.TryDecodeKey(entry[(separator + 1)..]) is not { } key)
            {
                problem = "Receipts:PreviousEncryptionKeys must be id:base64-of-32-bytes, separated by commas.";
                return null;
            }

            if (!keys.TryAdd(id, key))
            {
                problem = "Receipts:PreviousEncryptionKeys repeats a key id (or the current one).";
                return null;
            }
        }

        problem = null;
        return keys;
    }

    [GeneratedRegex("^[A-Za-z0-9._-]{1,32}$")]
    private static partial Regex KeyIdPattern();
}
