namespace Oshpazim.Domain;

/// <summary>
/// Business days and wall-clock times are Asia/Tashkent (SPEC "Texnik talablar"): UTC+5 all year, no daylight
/// saving. A fixed offset, so containers need no time zone database. Instants are stored in UTC.
/// </summary>
public static class TashkentTime
{
    public static readonly TimeSpan Offset = TimeSpan.FromHours(5);

    /// <summary>The Tashkent calendar date at <paramref name="now"/>.</summary>
    public static DateOnly Today(DateTimeOffset now) => DateOnly.FromDateTime(now.ToOffset(Offset).DateTime);

    /// <summary>The Tashkent wall-clock time at <paramref name="instant"/>.</summary>
    public static TimeOnly TimeOfDay(DateTimeOffset instant) => TimeOnly.FromDateTime(instant.ToOffset(Offset).DateTime);

    /// <summary>The UTC instant of Tashkent wall-clock <paramref name="time"/> on <paramref name="date"/>.</summary>
    public static DateTimeOffset At(DateOnly date, TimeOnly time) =>
        new DateTimeOffset(date.ToDateTime(time), Offset).ToUniversalTime();
}
