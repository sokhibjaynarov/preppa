using Oshpazim.Domain;

namespace Oshpazim.Domain.Tests;

public sealed class TashkentTimeTests
{
    [Fact]
    public void Today_IsTheTashkentDate()
    {
        // 20:00 UTC on 3 December is 01:00 on 4 December in Tashkent (UTC+5, no daylight saving).
        Assert.Equal(new DateOnly(2026, 12, 4), TashkentTime.Today(new DateTimeOffset(2026, 12, 3, 20, 0, 0, TimeSpan.Zero)));
        Assert.Equal(new DateOnly(2026, 12, 3), TashkentTime.Today(new DateTimeOffset(2026, 12, 3, 18, 59, 59, TimeSpan.Zero)));
    }

    [Fact]
    public void At_ConvertsTashkentWallTimeToUtc()
    {
        var instant = TashkentTime.At(new DateOnly(2026, 7, 1), new TimeOnly(11, 0));

        Assert.Equal(new DateTimeOffset(2026, 7, 1, 6, 0, 0, TimeSpan.Zero), instant);
        Assert.Equal(TimeSpan.Zero, instant.Offset);
    }

    [Fact]
    public void TimeOfDay_IsTheTashkentWallTime()
    {
        Assert.Equal(new TimeOnly(1, 30), TashkentTime.TimeOfDay(new DateTimeOffset(2026, 12, 3, 20, 30, 0, TimeSpan.Zero)));
    }
}
