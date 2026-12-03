namespace Oshpazim.Domain.Analytics;

/// <summary>An analytics event (table <c>events</c>). <see cref="Payload"/> is raw JSON (jsonb).</summary>
public sealed class AnalyticsEvent : ICookOwned
{
    public long Id { get; set; }

    public long CookId { get; set; }

    public long? UserId { get; set; }

    public EventType Type { get; set; }

    public string? Payload { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
