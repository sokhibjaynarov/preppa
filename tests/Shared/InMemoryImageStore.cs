using System.Collections.Concurrent;
using Oshpazim.Infrastructure.Images;

namespace Oshpazim.Tests.Shared;

/// <summary>Image store for tests: keeps objects in memory instead of R2.</summary>
public sealed class InMemoryImageStore : IImageStore
{
    private readonly ConcurrentDictionary<string, StoredObject> _objects = new();
    private readonly ConcurrentDictionary<string, Exception> _getFaults = new();
    private readonly ConcurrentDictionary<string, Exception> _prefixFaults = new();
    private readonly ConcurrentDictionary<string, Exception> _writeFaults = new();

    public IReadOnlyDictionary<string, StoredObject> Objects => _objects;

    public Task PutAsync(string key, byte[] content, string contentType, CancellationToken cancellationToken)
    {
        foreach (var (prefix, fault) in _writeFaults)
        {
            if (key.StartsWith(prefix, StringComparison.Ordinal))
            {
                return Task.FromException(fault);
            }
        }

        _objects[key] = new StoredObject(content, contentType);
        return Task.CompletedTask;
    }

    /// <summary>Makes every write under <paramref name="prefix"/> throw until <see cref="ClearWriteFaults"/> (e.g. R2 down).</summary>
    public void FailWritesUnder(string prefix, Exception error) => _writeFaults[prefix] = error;

    public void ClearWriteFaults(string prefix) => _writeFaults.TryRemove(prefix, out _);

    /// <summary>Makes every read of <paramref name="key"/> throw (e.g. an R2 timeout).</summary>
    public void FailReads(string key, Exception error) => _getFaults[key] = error;

    /// <summary>Makes every read under <paramref name="prefix"/> throw until <see cref="ClearReadFaults"/> (keys are not known yet).</summary>
    public void FailReadsUnder(string prefix, Exception error) => _prefixFaults[prefix] = error;

    public void ClearReadFaults(string prefix) => _prefixFaults.TryRemove(prefix, out _);

    public Task<byte[]?> GetAsync(string key, CancellationToken cancellationToken)
    {
        if (_getFaults.TryGetValue(key, out var fault))
        {
            return Task.FromException<byte[]?>(fault);
        }

        foreach (var (prefix, prefixFault) in _prefixFaults)
        {
            if (key.StartsWith(prefix, StringComparison.Ordinal))
            {
                return Task.FromException<byte[]?>(prefixFault);
            }
        }

        return Task.FromResult(_objects.TryGetValue(key, out var stored) ? stored.Content : null);
    }

    public Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        _objects.TryRemove(key, out _);
        return Task.CompletedTask;
    }

    public sealed record StoredObject(byte[] Content, string ContentType);
}
