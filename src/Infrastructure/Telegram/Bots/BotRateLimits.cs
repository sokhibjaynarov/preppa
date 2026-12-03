namespace Oshpazim.Infrastructure.Telegram.Bots;

/// <summary>
/// Send limits per bot (SPEC "Texnik qoidalar"; Bot API FAQ): under 30 messages a second per bot, 20 a minute
/// per group, about one a second per private chat with short bursts.
/// </summary>
public sealed record BotRateLimits
{
    public int PerBotPerSecond { get; init; } = 25;

    public int PerGroupPerMinute { get; init; } = 20;

    public int PerPrivateChatPerSecond { get; init; } = 1;

    /// <summary>Short burst a private chat may take before the one-a-second pace.</summary>
    public int PrivateChatBurst { get; init; } = 3;

    /// <summary>Calls that may wait in one bot's (or chat's) queue; beyond it a call fails at once.</summary>
    public int QueueLimit { get; init; } = 10_000;

    /// <summary>Attempts per call when Telegram answers 429; the call waits <c>retry_after</c> between them.</summary>
    public int MaxAttempts { get; init; } = 3;

    /// <summary>A longer <c>retry_after</c> fails the call instead of holding it.</summary>
    public TimeSpan MaxRetryAfter { get; init; } = TimeSpan.FromSeconds(60);
}
