using System.Threading.RateLimiting;
using Microsoft.Extensions.Options;

namespace Oshpazim.Api.Courier;

/// <summary>Limits of the anonymous courier routes (section <c>Courier</c>).</summary>
public sealed class CourierOptions
{
    public const string SectionName = "Courier";

    /// <summary>Requests a minute for one link (by its token's hash).</summary>
    public int PermitsPerMinute { get; set; } = 60;

    /// <summary>Requests a minute shared by every token that opens nothing (guessing is slowed down).</summary>
    public int UnknownTokenPermitsPerMinute { get; set; } = 30;
}

/// <summary>The one bucket every request with a missing, unknown, expired or revoked token takes from.</summary>
public sealed class CourierMissLimiter(IOptions<CourierOptions> options) : IDisposable
{
    private readonly FixedWindowRateLimiter _limiter = new(new FixedWindowRateLimiterOptions
    {
        PermitLimit = options.Value.UnknownTokenPermitsPerMinute,
        Window = TimeSpan.FromMinutes(1),
        QueueLimit = 0,
    });

    public bool TryTake()
    {
        using var lease = _limiter.AttemptAcquire();
        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();
}
