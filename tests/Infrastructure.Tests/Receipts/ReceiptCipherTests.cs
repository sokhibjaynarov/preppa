using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Oshpazim.Infrastructure.Receipts;

namespace Oshpazim.Infrastructure.Tests.Receipts;

/// <summary>Step 16: receipts are encrypted on the server (AES-256-GCM, random nonce per object, key id for rotation).</summary>
public sealed class ReceiptCipherTests
{
    internal static string NewKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    internal static ReceiptCipher Cipher(string key, string keyId = "1", string previous = "") =>
        new(Options.Create(new ReceiptOptions { Bucket = "receipts", EncryptionKey = key, EncryptionKeyId = keyId, PreviousEncryptionKeys = previous }));

    private static readonly byte[] Image = Encoding.ASCII.GetBytes("RIFF....WEBPVP8 a receipt with 1 250 000 so'm");

    [Fact]
    public void RoundTrip_AndEveryObjectGetsItsOwnNonce()
    {
        var cipher = Cipher(NewKey());

        var first = cipher.Encrypt("7/a", Image);
        var second = cipher.Encrypt("7/a", Image);

        Assert.Equal(Image, cipher.Decrypt("7/a", first));
        Assert.NotEqual(first, second);
        Assert.False(ReceiptCipherTestsExtensions.Contains(first, "WEBP"));
        Assert.False(ReceiptCipherTestsExtensions.Contains(first, "1 250 000"));
        Assert.Equal("1", ReceiptCipher.KeyIdOf(first));
    }

    [Theory]
    [InlineData(0)] // the header (magic)
    [InlineData(7)] // the nonce
    [InlineData(-20)] // the ciphertext
    [InlineData(-1)] // the tag
    public void TamperedObject_IsRefused(int position)
    {
        var cipher = Cipher(NewKey());
        var blob = cipher.Encrypt("7/a", Image);
        var index = position >= 0 ? position : blob.Length + position;
        blob[index] ^= 0x01;

        Assert.ThrowsAny<CryptographicException>(() => cipher.Decrypt("7/a", blob));
    }

    /// <summary>The object key is bound in (associated data): a blob copied under another key does not open.</summary>
    [Fact]
    public void BlobUnderAnotherObjectKey_IsRefused()
    {
        var cipher = Cipher(NewKey());
        var blob = cipher.Encrypt("7/a", Image);

        Assert.ThrowsAny<CryptographicException>(() => cipher.Decrypt("8/a", blob));
    }

    [Fact]
    public void WrongKey_IsRefused()
    {
        var blob = Cipher(NewKey()).Encrypt("7/a", Image);

        Assert.ThrowsAny<CryptographicException>(() => Cipher(NewKey()).Decrypt("7/a", blob));
    }

    /// <summary>Rotation: a new key encrypts, the previous key (by its id) still decrypts old objects.</summary>
    [Fact]
    public void Rotation_OldObjectsStillOpen_NewOnesUseTheNewKey()
    {
        var oldKey = NewKey();
        var old = Cipher(oldKey, "2026a").Encrypt("7/a", Image);

        var rotated = Cipher(NewKey(), "2026b", previous: $"2026a:{oldKey}");

        Assert.Equal(Image, rotated.Decrypt("7/a", old));
        var fresh = rotated.Encrypt("7/b", Image);
        Assert.Equal("2026b", ReceiptCipher.KeyIdOf(fresh));
        Assert.ThrowsAny<CryptographicException>(() => Cipher(oldKey, "2026a").Decrypt("7/b", fresh));
    }

    [Fact]
    public void UnknownKeyId_IsRefused()
    {
        var blob = Cipher(NewKey(), "old").Encrypt("7/a", Image);

        Assert.ThrowsAny<CryptographicException>(() => Cipher(NewKey(), "new").Decrypt("7/a", blob));
    }

    [Fact]
    public void Garbage_IsRefused()
    {
        var cipher = Cipher(NewKey());

        Assert.ThrowsAny<CryptographicException>(() => cipher.Decrypt("7/a", [1, 2, 3]));
        Assert.ThrowsAny<CryptographicException>(() => cipher.Decrypt("7/a", Image));
    }
}

internal static class ReceiptCipherTestsExtensions
{
    public static bool Contains(byte[] data, string ascii) =>
        data.AsSpan().IndexOf(Encoding.ASCII.GetBytes(ascii)) >= 0;
}
