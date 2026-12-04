using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Api.Cooks;

/// <summary>
/// "Oxirgi faollik" (SPEC "Metrikalar ta'riflari"): panel use sets <c>cooks.last_active_at</c>, at most once per
/// <see cref="Interval"/> per cook. A per-process memory skips the database on most requests; the conditional UPDATE
/// keeps "once per 5 minutes" true across processes too. A failure here never fails the cook's request.
/// </summary>
public sealed class CookActivityTracker(TimeProvider time, ILogger<CookActivityTracker> logger)
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    private readonly ConcurrentDictionary<long, DateTimeOffset> _written = new();

    public async Task TouchAsync(OshpazimDbContext db, long cookId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        if (_written.TryGetValue(cookId, out var last) && now - last < Interval)
        {
            return;
        }

        try
        {
            var staleBefore = now - Interval;
            await db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
                .Where(cook => cook.Id == cookId && (cook.LastActiveAt == null || cook.LastActiveAt <= staleBefore))
                .ExecuteUpdateAsync(set => set.SetProperty(cook => cook.LastActiveAt, now), cancellationToken);
            _written[cookId] = now;
        }
        catch (Exception exception) when ((exception is DbUpdateException or Npgsql.NpgsqlException or InvalidOperationException)
            && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Recording the last activity of cook {CookId} failed.", cookId);
        }
    }
}
