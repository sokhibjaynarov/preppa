namespace Oshpazim.Domain.Platform;

/// <summary>
/// When an owner alert that repeats at most every so often (e.g. "webhook'da muammo": 30 minutes) was last queued,
/// per event key such as <c>webhook:&lt;botId&gt;</c>.
/// </summary>
public sealed class AlertThrottle
{
    public required string Key { get; set; }

    public DateTimeOffset SentAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
