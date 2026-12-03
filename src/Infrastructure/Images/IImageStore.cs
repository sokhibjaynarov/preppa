namespace Oshpazim.Infrastructure.Images;

public interface IImageStore
{
    Task PutAsync(string key, byte[] content, string contentType, CancellationToken cancellationToken);

    Task<byte[]?> GetAsync(string key, CancellationToken cancellationToken);

    Task DeleteAsync(string key, CancellationToken cancellationToken);
}
