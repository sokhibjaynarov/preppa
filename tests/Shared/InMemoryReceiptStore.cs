using System.Collections.Concurrent;
using Oshpazim.Infrastructure.Images;
using Oshpazim.Infrastructure.Receipts;

namespace Oshpazim.Tests.Shared;

/// <summary>The private receipts bucket for tests: encrypted objects in memory, with R2 outages on demand.</summary>
public sealed class InMemoryReceiptStore : IReceiptStore
{
    private readonly ConcurrentDictionary<string, byte[]> _objects = new();
    private int _failPuts;
    private int _failGets;
    private int _failDeletes;

    public IReadOnlyDictionary<string, byte[]> Objects => _objects;

    public bool IsConfigured => true;

    public List<string> Deleted { get; } = [];

    /// <summary>The next <paramref name="count"/> writes fail as if R2 were down.</summary>
    public void FailPuts(int count = int.MaxValue) => Volatile.Write(ref _failPuts, count);

    public void FailGets(int count = int.MaxValue) => Volatile.Write(ref _failGets, count);

    public void FailDeletes(int count = int.MaxValue) => Volatile.Write(ref _failDeletes, count);

    public void Heal()
    {
        Volatile.Write(ref _failPuts, 0);
        Volatile.Write(ref _failGets, 0);
        Volatile.Write(ref _failDeletes, 0);
    }

    public Task PutAsync(string key, byte[] content, CancellationToken cancellationToken)
    {
        if (Take(ref _failPuts))
        {
            return Task.FromException(new ImageStoreUnavailableException(new TimeoutException()));
        }

        _objects[key] = content;
        return Task.CompletedTask;
    }

    public Task<byte[]?> GetAsync(string key, CancellationToken cancellationToken)
    {
        if (Take(ref _failGets))
        {
            return Task.FromException<byte[]?>(new ImageStoreUnavailableException(new TimeoutException()));
        }

        return Task.FromResult(_objects.TryGetValue(key, out var content) ? content : null);
    }

    public Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        if (Take(ref _failDeletes))
        {
            return Task.FromException(new ImageStoreUnavailableException(new TimeoutException()));
        }

        _objects.TryRemove(key, out _);
        lock (Deleted)
        {
            Deleted.Add(key);
        }

        return Task.CompletedTask;
    }

    /// <summary>Replaces a stored object's bytes (a tampered or corrupted object).</summary>
    public void Overwrite(string key, byte[] content) => _objects[key] = content;

    private static bool Take(ref int counter)
    {
        while (true)
        {
            var current = Volatile.Read(ref counter);
            if (current <= 0)
            {
                return false;
            }

            if (Interlocked.CompareExchange(ref counter, current == int.MaxValue ? current : current - 1, current) == current)
            {
                return true;
            }
        }
    }
}
