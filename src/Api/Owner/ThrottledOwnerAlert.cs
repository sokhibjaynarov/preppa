using Oshpazim.Api.Telegram;
using Oshpazim.Api.Telegram.Platform;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Owner;

/// <summary>
/// An owner alert that repeats at most once per interval (<see cref="AlertThrottles"/>, 7-qadam dedupe), queued in
/// its own transaction with the throttle claim: a rollback releases the claim.
/// </summary>
public static class ThrottledOwnerAlert
{
    /// <param name="onlyOwnerTelegramIds">Only these owners hear about it (tests share the owners); null: every owner.</param>
    /// <returns>True when the alert was queued now; false when the throttle held it back.</returns>
    public static async Task<bool> SendAsync(
        IServiceProvider services,
        string throttleKey,
        TimeSpan interval,
        string templateKey,
        IReadOnlyCollection<long>? onlyOwnerTelegramIds,
        CancellationToken cancellationToken,
        params (string Name, string Value)[] values)
    {
        var db = services.GetRequiredService<OshpazimDbContext>();
        var now = services.GetRequiredService<TimeProvider>().GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await AlertThrottles.TryTakeAsync(db, throttleKey, now, interval, cancellationToken))
        {
            return false;
        }

        var alerts = services.GetRequiredService<PlatformAlerts>();
        foreach (var owner in await services.GetRequiredService<OwnerBot>().OwnersAsync(cancellationToken))
        {
            if (onlyOwnerTelegramIds is null || onlyOwnerTelegramIds.Contains(owner.TelegramUserId))
            {
                await alerts.SendAsync(owner.TelegramUserId, owner.Language, templateKey, null, null, cancellationToken, values);
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        services.GetRequiredService<AfterCommit>().Run();
        return true;
    }
}
