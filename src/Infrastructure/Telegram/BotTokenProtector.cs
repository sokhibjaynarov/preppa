using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace Oshpazim.Infrastructure.Telegram;

/// <summary>AES-256-GCM; layout <c>version(1)=0x01 || nonce(12) || ciphertext || tag(16)</c>, associated data = bot id (int64 big-endian).</summary>
public sealed class BotTokenProtector : IBotTokenProtector
{
    private const byte Version = 0x01;
    private const int NonceSize = 12;
    private const int TagSize = 16;

    private readonly byte[] _key;

    public BotTokenProtector(IOptions<TelegramOptions> options)
    {
        _key = TelegramOptionsValidator.TryDecodeKey(options.Value.TokenEncryptionKey)
            ?? throw new InvalidOperationException("Telegram:TokenEncryptionKey must be base64 of exactly 32 bytes.");
    }

    public byte[] Protect(long botId, string token)
    {
        var plaintext = Encoding.UTF8.GetBytes(token);
        var result = new byte[1 + NonceSize + plaintext.Length + TagSize];
        result[0] = Version;
        var nonce = result.AsSpan(1, NonceSize);
        RandomNumberGenerator.Fill(nonce);

        using var aes = new AesGcm(_key, TagSize);
        aes.Encrypt(
            nonce,
            plaintext,
            result.AsSpan(1 + NonceSize, plaintext.Length),
            result.AsSpan(1 + NonceSize + plaintext.Length, TagSize),
            AssociatedData(botId));
        CryptographicOperations.ZeroMemory(plaintext);
        return result;
    }

    public string Unprotect(long botId, byte[] protectedToken)
    {
        ArgumentNullException.ThrowIfNull(protectedToken);
        if (protectedToken.Length < 1 + NonceSize + TagSize || protectedToken[0] != Version)
        {
            throw new CryptographicException("Protected bot token has an unsupported format.");
        }

        var cipherLength = protectedToken.Length - 1 - NonceSize - TagSize;
        var plaintext = new byte[cipherLength];
        try
        {
            using var aes = new AesGcm(_key, TagSize);
            aes.Decrypt(
                protectedToken.AsSpan(1, NonceSize),
                protectedToken.AsSpan(1 + NonceSize, cipherLength),
                protectedToken.AsSpan(1 + NonceSize + cipherLength, TagSize),
                plaintext,
                AssociatedData(botId));
            return Encoding.UTF8.GetString(plaintext);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private static byte[] AssociatedData(long botId)
    {
        var data = new byte[sizeof(long)];
        BinaryPrimitives.WriteInt64BigEndian(data, botId);
        return data;
    }
}
