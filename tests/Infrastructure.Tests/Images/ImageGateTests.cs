using Oshpazim.Infrastructure.Images;
using Oshpazim.Tests.Shared;
using static Oshpazim.Infrastructure.Tests.Images.TestImages;

namespace Oshpazim.Infrastructure.Tests.Images;

public sealed class ImageGateTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AtMostTwoConversionsRunAtOnce()
    {
        var gate = new ImageGate();
        var running = 0;
        var maxRunning = 0;
        using var release = new ManualResetEventSlim();
        var twoStarted = new TaskCompletionSource();

        int Work()
        {
            var now = Interlocked.Increment(ref running);
            InterlockedMax(ref maxRunning, now);
            if (now == 2)
            {
                twoStarted.TrySetResult();
            }

            release.Wait(TimeSpan.FromSeconds(10));
            Interlocked.Decrement(ref running);
            return now;
        }

        var tasks = Enumerable.Range(0, 5).Select(_ => Task.Run(() => gate.RunAsync(Work, Ct), Ct)).ToList();
        await twoStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        await Task.Delay(200, Ct); // give a third conversion the chance to start if the gate let it
        Assert.Equal(2, Volatile.Read(ref running));

        release.Set();
        await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(10), Ct);
        Assert.Equal(2, maxRunning);
    }

    [Fact]
    public async Task UploadWaitsForAFreeSlot()
    {
        var gate = new ImageGate(maxConcurrent: 1);
        var store = new InMemoryImageStore();
        var uploads = new ImageUploads(store, gate);
        using var release = new ManualResetEventSlim();
        var holding = Task.Run(() => gate.RunAsync(() => release.Wait(TimeSpan.FromSeconds(10)), Ct), Ct);
        await Task.Delay(100, Ct);

        var upload = uploads.UploadAsync(new MemoryStream(Jpeg(100, 100)), "cooks/1/dishes", Ct);
        await Task.Delay(200, Ct);
        Assert.False(upload.IsCompleted);
        Assert.Empty(store.Objects);

        release.Set();
        await upload.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        await holding;
        Assert.Single(store.Objects);
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int current;
        while (value > (current = Volatile.Read(ref target))
            && Interlocked.CompareExchange(ref target, value, current) != current)
        {
        }
    }
}
