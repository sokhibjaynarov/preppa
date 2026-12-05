using Oshpazim.Api.Telegram.MenuPosts;

namespace Oshpazim.Api.Tests.Telegram;

/// <summary>Pure logic of the UpdateMenuPosts slow-cycle alert (step 15, B5 is measured first): no database.</summary>
public sealed class SlowCycleMonitorTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan Slow = TimeSpan.FromSeconds(25);
    private static readonly TimeSpan Normal = TimeSpan.FromSeconds(1);

    private static SlowCycleMonitor Monitor() => new(Limit, 3);

    [Fact]
    public void ThreeSlowInARow_AlertOnce_ThenNoRepeat_UntilANormalCycleRearms()
    {
        var monitor = Monitor();

        Assert.False(monitor.Record(Slow));
        Assert.False(monitor.Record(Slow));
        Assert.True(monitor.Record(Slow));
        Assert.False(monitor.Record(Slow));

        Assert.False(monitor.Record(Normal));
        Assert.False(monitor.Record(Slow));
        Assert.False(monitor.Record(Slow));
        Assert.True(monitor.Record(Slow));
    }

    [Fact]
    public void NormalCycleBetweenSlowOnes_ResetsTheCount()
    {
        var monitor = Monitor();

        Assert.False(monitor.Record(Slow));
        Assert.False(monitor.Record(Slow));
        Assert.False(monitor.Record(Normal));
        Assert.False(monitor.Record(Slow));
        Assert.False(monitor.Record(Slow));
    }

    [Fact]
    public void ExactlyTheThreshold_IsNotSlow()
    {
        var monitor = Monitor();

        Assert.False(monitor.IsSlow(Limit));
        Assert.True(monitor.IsSlow(Limit + TimeSpan.FromMilliseconds(1)));
        for (var i = 0; i < 5; i++)
        {
            Assert.False(monitor.Record(Limit));
        }
    }
}
