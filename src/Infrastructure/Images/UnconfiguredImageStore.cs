namespace Oshpazim.Infrastructure.Images;

/// <summary>Used when R2 is not configured: every call fails with <see cref="ImageStoreUnavailableException"/>.</summary>
internal sealed class UnconfiguredImageStore : IImageStore
{
    public Task PutAsync(string key, byte[] content, string contentType, CancellationToken cancellationToken) =>
        throw new ImageStoreUnavailableException();

    public Task<byte[]?> GetAsync(string key, CancellationToken cancellationToken) =>
        throw new ImageStoreUnavailableException();

    public Task DeleteAsync(string key, CancellationToken cancellationToken) =>
        throw new ImageStoreUnavailableException();
}
