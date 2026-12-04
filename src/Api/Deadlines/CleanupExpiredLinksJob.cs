using Hangfire;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Api.Deadlines;

/// <summary>
/// CleanupExpiredLinks (SPEC "Background job'lar"), daily 04:00 Tashkent: deletes expired invite links that were never
/// used (a used one stays: it records who joined through it). Courier links are never deleted, because
/// <c>payments.courier_link_id</c> records which courier collected the cash: an expired one only loses its token
/// (<c>token</c> = NULL, <c>revoked_at</c>). Platform code across cooks: EF with the filter ignored, no raw SQL.
/// </summary>
public sealed class CleanupExpiredLinksJob(OshpazimDbContext db, TimeProvider time, ILogger<CleanupExpiredLinksJob> logger)
{
    public const string Id = "cleanup-expired-links";

    [AutomaticRetry(Attempts = 3)]
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var invites = await db.Invites
            .Where(invite => invite.ExpiresAt < now && invite.UsedAt == null)
            .ExecuteDeleteAsync(cancellationToken);
        var couriers = await db.CourierLinks.IgnoreQueryFilters([TenantFilter.Name])
            .Where(link => link.ExpiresAt < now && link.Token != null)
            .ExecuteUpdateAsync(set => set.SetProperty(link => link.Token, (string?)null).SetProperty(link => link.RevokedAt, now), cancellationToken);
        logger.LogInformation("Expired links cleaned up: {Invites} invites deleted, {Couriers} courier tokens revoked.", invites, couriers);
    }
}
