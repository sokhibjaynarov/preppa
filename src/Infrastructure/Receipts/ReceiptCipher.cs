using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace Oshpazim.Infrastructure.Receipts;

/// <summary>
/// AES-256-GCM for receipt objects. Layout: <c>"OSR" 0x01 || keyIdLength(1) || keyId(ASCII) || nonce(12) || ciphertext || tag(16)</c>.
/// The associated data is the header (through the key id) plus the object key, so neither the key id nor the object's
/// place can be swapped without the tag failing. A fresh random nonce per object. Old keys decrypt by id (rotation).
/// </summary>
public sealed class ReceiptCipher
{
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private static readonly byte[] Magic = "OSR\u0001"u8.ToArray();

    private readonly IReadOnlyDictionary<string, byte[]> _keys;

    public ReceiptCipher(IOptions<ReceiptOptions> options)
    {
        var settings = options.Value;
        _keys = settings.TryReadKeys(out var problem) ?? throw new InvalidOperationException(problem);
        CurrentKeyId = settings.EncryptionKeyId;
    }

    /// <summary>The id written into new objects (stored on the row too).</summary>
    public string CurrentKeyId { get; }

    public byte[] Encrypt(string objectKey, byte[] plaintext)
    {
        var header = Header(CurrentKeyId);
        var result = new byte[header.Length + NonceSize + plaintext.Length + TagSize];
        header.CopyTo(result, 0);
        var nonce = result.AsSpan(header.Length, NonceSize);
        RandomNumberGenerator.Fill(nonce);

        using var aes = new AesGcm(_keys[CurrentKeyId], TagSize);
        aes.Encrypt(
            nonce,
            plaintext,
            result.AsSpan(header.Length + NonceSize, plaintext.Length),
            result.AsSpan(header.Length + NonceSize + plaintext.Length, TagSize),
            AssociatedData(header, objectKey));
        return result;
    }

    /// <summary>Throws <see cref="CryptographicException"/> for a tampered, foreign, garbled or unknown-key object.</summary>
    public byte[] Decrypt(string objectKey, byte[] blob)
    {
        var keyId = KeyIdOf(blob);
        if (!_keys.TryGetValue(keyId, out var key))
        {
            throw new CryptographicException("The receipt was encrypted with an unknown key id.");
        }

        var headerLength = Magic.Length + 1 + keyId.Length;
        var cipherLength = blob.Length - headerLength - NonceSize - TagSize;
        if (cipherLength < 0)
        {
            throw new CryptographicException("The receipt object is truncated.");
        }

        var plaintext = new byte[cipherLength];
        using var aes = new AesGcm(key, TagSize);
        aes.Decrypt(
            blob.AsSpan(headerLength, NonceSize),
            blob.AsSpan(headerLength + NonceSize, cipherLength),
            blob.AsSpan(headerLength + NonceSize + cipherLength, TagSize),
            plaintext,
            AssociatedData(blob.AsSpan(0, headerLength).ToArray(), objectKey));
        return plaintext;
    }

    /// <summary>The key id in an object's header.</summary>
    public static string KeyIdOf(byte[] blob)
    {
        if (blob.Length < Magic.Length + 1 || !blob.AsSpan(0, Magic.Length).SequenceEqual(Magic))
        {
            throw new CryptographicException("Not a receipt object.");
        }

        var length = blob[Magic.Length];
        if (length == 0 || blob.Length < Magic.Length + 1 + length)
        {
            throw new CryptographicException("Not a receipt object.");
        }

        return Encoding.ASCII.GetString(blob, Magic.Length + 1, length);
    }

    private static byte[] Header(string keyId)
    {
        var id = Encoding.ASCII.GetBytes(keyId);
        return [.. Magic, (byte)id.Length, .. id];
    }

    private static byte[] AssociatedData(byte[] header, string objectKey) => [.. header, .. Encoding.UTF8.GetBytes(objectKey)];
}
