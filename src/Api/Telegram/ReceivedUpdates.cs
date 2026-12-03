using Microsoft.EntityFrameworkCore;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Telegram;

/// <summary>
/// Each (bot id, update id) runs once (SPEC "Texnik qoidalar"). An update is claimed before its handler runs; a
/// handler that throws releases the claim, so Telegram's redelivery runs it again instead of being skipped.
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

    public Task ReleaseAsync(long botId, long updateId) =>
        db.ReceivedUpdates
            .Where(update => update.BotId == botId && update.UpdateId == updateId)
            .ExecuteDeleteAsync(CancellationToken.None);

    public Task<int> DeleteOlderThanAsync(DateTimeOffset cutoff, CancellationToken cancellationToken) =>
        db.ReceivedUpdates.Where(update => update.CreatedAt < cutoff).ExecuteDeleteAsync(cancellationToken);
}
