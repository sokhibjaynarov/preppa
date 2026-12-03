using System.Collections.Concurrent;
using Oshpazim.Infrastructure.Images;

namespace Oshpazim.Tests.Shared;

/// <summary>Image store for tests: keeps objects in memory instead of R2.</summary>
public sealed class InMemoryImageStore : IImageStore
{
    private readonly ConcurrentDictionary<string, StoredObject> _objects = new();

    public IReadOnlyDictionary<string, StoredObject> Objects => _objects;

    public Task PutAsync(string key, byte[] content, string contentType, CancellationToken cancellationToken)
    {
        _objects[key] = new StoredObject(content, contentType);
        return Task.CompletedTask;
    }

    public Task<byte[]?> GetAsync(string key, CancellationToken cancellationToken) =>
        Task.FromResult(_objects.TryGetValue(key, out var stored) ? stored.Content : null);

    public Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        _objects.TryRemove(key, out _);
        return Task.CompletedTask;
    }

    public sealed record StoredObject(byte[] Content, string ContentType);
}
