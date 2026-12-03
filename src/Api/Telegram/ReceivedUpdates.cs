using Microsoft.EntityFrameworkCore;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Telegram;

/// <summary>
/// Each (bot id, update id) runs once (SPEC "Texnik qoidalar"). The claim is made in the webhook's transaction, so it
/// commits only with the handler's changes; a failed handler rolls it back and Telegram's redelivery runs again.
/// </summary>
public sealed class ReceivedUpdates(OshpazimDbContext db)
{
    public static readonly TimeSpan Retention = TimeSpan.FromDays(7);

    /// <returns>False when the update was already claimed: a redelivery or a concurrent duplicate.</returns>
    public async Task<bool> TryClaimAsync(long botId, long updateId, string kind, CancellationToken cancellationToken)
    {
        // telegram_updates has no cook_id: a platform table, no tenant clause to add.
        var inserted = await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO telegram_updates (bot_id, update_id, kind)
            VALUES ({botId}, {updateId}, {kind})
            ON CONFLICT (bot_id, update_id) DO NOTHING
            """,
            cancellationToken);
        return inserted == 1;
    }

    public Task<int> DeleteOlderThanAsync(DateTimeOffset cutoff, CancellationToken cancellationToken) =>
        db.ReceivedUpdates.Where(update => update.CreatedAt < cutoff).ExecuteDeleteAsync(cancellationToken);
}
