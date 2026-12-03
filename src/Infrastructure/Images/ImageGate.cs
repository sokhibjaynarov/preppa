namespace Oshpazim.Infrastructure.Images;

/// <summary>
/// Limits how many image conversions run at once (one singleton per process), so a burst of large uploads
/// cannot multiply the decode memory. Callers wait for a free slot.
/// </summary>
public sealed class ImageGate(int maxConcurrent = 2)
{
    private readonly SemaphoreSlim _slots = new(maxConcurrent, maxConcurrent);

    public async Task<T> RunAsync<T>(Func<T> work, CancellationToken cancellationToken)
    {
        await _slots.WaitAsync(cancellationToken);
        try
        {
            return work();
        }
        finally
        {
            _slots.Release();
        }
    }

    public Task RunAsync(Action work, CancellationToken cancellationToken) =>
        RunAsync(
            () =>
            {
                work();
                return true;
            },
            cancellationToken);
}
