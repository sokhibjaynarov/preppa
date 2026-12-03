using System.Security.Cryptography;

namespace Oshpazim.Infrastructure.Telegram;

/// <summary>Encrypts cook bot tokens at rest, bound to the bot row they belong to.</summary>
public interface IBotTokenProtector
{
    /// <summary>Returns <c>0x01 || nonce(12) || ciphertext || tag(16)</c>; <paramref name="botId"/> is the associated data.</summary>
    byte[] Protect(long botId, string token);

    /// <exception cref="CryptographicException">The data is malformed or tampered with, or the bot id or key differs.</exception>
    string Unprotect(long botId, byte[] protectedToken);
}
