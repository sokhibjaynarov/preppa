using Oshpazim.Infrastructure.Images;

namespace Oshpazim.Infrastructure.Receipts;

/// <summary>An encrypted receipt object: its key, the key id that encrypted it and its size.</summary>
public sealed record StoredReceipt(string ObjectKey, string KeyId, int SizeBytes);

/// <summary>
/// Receipt images in and out of the private bucket (SPEC "Karta cheki"): an upload (at most 10 MB) is re-encoded to WebP
/// (at most 1600 px, metadata dropped) before it is encrypted, so the original file is never stored; a read decrypts.
/// </summary>
public sealed class ReceiptFiles(IReceiptStore store, ReceiptCipher? cipher, ImageGate gate)
{
    public const int MaxSide = 1600;

    public bool IsConfigured => store.IsConfigured && cipher is not null;

    /// <summary>
    /// Throws <see cref="ImageRejectedException"/> (too large, not an image; nothing stored) or
    /// <see cref="ImageStoreUnavailableException"/> (not configured, R2 down).
    /// </summary>
    public async Task<StoredReceipt> SaveAsync(Stream upload, long cookId, CancellationToken cancellationToken)
    {
        var source = await ImageUploads.ReadAtMostAsync(upload, ImageProcessor.MaxBytes, cancellationToken);
        var image = await gate.RunAsync(() => ImageProcessor.ToWebp(source, MaxSide), cancellationToken);
        var active = Cipher();
        var key = $"{cookId}/{Guid.CreateVersion7():N}";
        var encrypted = active.Encrypt(key, image.Content);
        await store.PutAsync(key, encrypted, cancellationToken);
        return new StoredReceipt(key, active.CurrentKeyId, encrypted.Length);
    }

    /// <summary>The decrypted WebP, or null when the object is gone. Throws on a tampered object or an unknown key.</summary>
    public async Task<byte[]?> ReadAsync(string objectKey, CancellationToken cancellationToken)
    {
        var active = Cipher();
        var blob = await store.GetAsync(objectKey, cancellationToken);
        return blob is null ? null : active.Decrypt(objectKey, blob);
    }

    public Task DeleteAsync(string objectKey, CancellationToken cancellationToken) => store.DeleteAsync(objectKey, cancellationToken);

    private ReceiptCipher Cipher() => cipher ?? throw new ImageStoreUnavailableException();
}
