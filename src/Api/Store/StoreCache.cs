using System.Collections.Concurrent;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Preppa.Api.Store;

/// <summary>
/// The public sites' answers, kept for <see cref="StoreOptions.CacheFor"/>. However many people open a site at once, one
/// question goes to the database and the others wait for it; and all sites together never hold more than
/// <see cref="Connections"/> of the API's connections (16 in production), so a busy site cannot stop the Mini App.
/// </summary>
public sealed class StoreCache(IServiceScopeFactory scopes, IOptions<StoreOptions> options) : IDisposable
{
    public const int Connections = 4;

    /// <summary>Answers kept at most: names and ids nobody has are kept too, and a script can make up any number of them.</summary>
    private const int MaxAnswers = 5_000;

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private readonly MemoryCache _answers = new(new MemoryCacheOptions { SizeLimit = MaxAnswers });
    private readonly ConcurrentDictionary<string, Lazy<Task<object?>>> _loading = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _connections = new(Connections);

    /// <summary>
    /// The answer of <paramref name="key"/>. <paramref name="load"/> runs in a scope of its own and is not cancelled with the
    /// request that began it: others wait for the same answer. Throws <see cref="TimeoutException"/> when it takes too long.
    /// </summary>
    public async Task<T> GetAsync<T>(string key, Func<IServiceProvider, CancellationToken, Task<T>> load, CancellationToken cancellationToken)
    {
        if (_answers.TryGetValue(key, out var kept))
        {
            return (T)kept!;
        }

        var loading = _loading.GetOrAdd(key, _ => new Lazy<Task<object?>>(() => LoadAsync(key, load)));
        return (T)(await loading.Value.WaitAsync(cancellationToken))!;
    }

    public void Dispose()
    {
        _answers.Dispose();
        _connections.Dispose();
    }

    /// <summary>
    /// Work that is not kept (a visitor's cart, a count), within the same connections. It is not cancelled with the request:
    /// a phone that has gone to Telegram closes it. Throws <see cref="TimeoutException"/> when it takes too long.
    /// </summary>
    public async Task<T> RunAsync<T>(Func<IServiceProvider, CancellationToken, Task<T>> work)
    {
        using var patience = new CancellationTokenSource(Patience);
        try
        {
            await _connections.WaitAsync(patience.Token);
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                return await work(scope.ServiceProvider, patience.Token);
            }
            finally
            {
                _connections.Release();
            }
        }
        catch (OperationCanceledException) when (patience.IsCancellationRequested)
        {
            throw new TimeoutException("The database did not answer a public site in time.");
        }
    }

    private async Task<object?> LoadAsync<T>(string key, Func<IServiceProvider, CancellationToken, Task<T>> load)
    {
        try
        {
            var answer = await RunAsync(load);
            if (options.Value.CacheFor > TimeSpan.Zero)
            {
                _answers.Set(key, (object?)answer, new MemoryCacheEntryOptions { Size = 1, AbsoluteExpirationRelativeToNow = options.Value.CacheFor });
            }

            return answer;
        }
        finally
        {
            _loading.TryRemove(key, out _);
        }
    }
}
