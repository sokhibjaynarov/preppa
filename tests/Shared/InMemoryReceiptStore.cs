using System.Collections.Concurrent;
using Oshpazim.Infrastructure.Images;
using Oshpazim.Infrastructure.Receipts;

namespace Oshpazim.Tests.Shared;

/// <summary>
/// The private receipts bucket for tests: encrypted objects in memory, with R2 outages on demand. Outages are set per key
/// prefix (a cook's <c>{cookId}/</c>), so parallel tests sharing one host do not trip each other.
/// </summary>
public sealed class InMemoryReceiptStore : IReceiptStore
{
    private readonly ConcurrentDictionary<string, byte[]> _objects = new();
    private readonly ConcurrentDictionary<(string Operation, string Prefix), int> _faults = new();
    private readonly ConcurrentQueue<string> _deleted = new();

    public IReadOnlyDictionary<string, byte[]> Objects => _objects;

    public bool IsConfigured => true;

    /// <summary>Every key a delete was called for (also missing ones).</summary>
    public IReadOnlyCollection<string> Deleted => _deleted;

    /// <summary>The next <paramref name="count"/> writes under <paramref name="prefix"/> fail as if R2 were down.</summary>
    public void FailPuts(string prefix = "", int count = int.MaxValue) => _faults[("put", prefix)] = count;

    public void FailGets(string prefix = "", int count = int.MaxValue) => _faults[("get", prefix)] = count;

    public void FailDeletes(string prefix = "", int count = int.MaxValue) => _faults[("delete", prefix)] = count;

    public void Heal(string prefix = "")
    {
        foreach (var operation in new[] { "put", "get", "delete" })
        {
            _faults.TryRemove((operation, prefix), out _);
        }
    }

    public Task PutAsync(string key, byte[] content, CancellationToken cancellationToken)
    {
        if (Take("put", key))
        {
            return Task.FromException(new ImageStoreUnavailableException(new TimeoutException()));
        }

        _objects[key] = content;
        return Task.CompletedTask;
    }

    public Task<byte[]?> GetAsync(string key, CancellationToken cancellationToken)
    {
        if (Take("get", key))
        {
            return Task.FromException<byte[]?>(new ImageStoreUnavailableException(new TimeoutException()));
        }

        return Task.FromResult(_objects.TryGetValue(key, out var content) ? content : null);
    }

    public Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        if (Take("delete", key))
        {
            return Task.FromException(new ImageStoreUnavailableException(new TimeoutException()));
        }

        _objects.TryRemove(key, out _);
        _deleted.Enqueue(key);
        return Task.CompletedTask;
    }

    /// <summary>Replaces a stored object's bytes (a tampered or corrupted object).</summary>
    public void Overwrite(string key, byte[] content) => _objects[key] = content;

    private bool Take(string operation, string key)
    {
        foreach (var ((op, prefix), _) in _faults)
        {
            if (op != operation || !key.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            while (_faults.TryGetValue((op, prefix), out var left) && left > 0)
            {
                var next = left == int.MaxValue ? left : left - 1;
                if (_faults.TryUpdate((op, prefix), next, left))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
