using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Preppa.Domain.Finance;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Infrastructure.Receipts;

/// <summary>
/// Receipt retention (SPEC "Karta cheki" → "Maxfiylik va saqlash muddati"). A receipt row is deleted 90 days after the
/// upload; its R2 object is deleted through <c>receipt_deletions</c>, an outbox queued in the same transaction as the row
/// delete: <see cref="ProcessDeletionsAsync"/> deletes each object that no receipt row holds, retries with a growing wait
/// on an R2 error, and counts a missing object as done. The payment and the ledger stay. Platform code across cooks (the
/// tenant filter is ignored); <c>cookIds</c> narrows a run to some cooks (tests).
/// </summary>
public sealed class ReceiptRetention(PreppaDbContext db, ReceiptFiles files, TimeProvider clock, ILogger<ReceiptRetention> logger)
{
    public static readonly TimeSpan Keep = TimeSpan.FromDays(90);

    public const int BatchSize = 500;

    public const int DeletionsPerRun = 200;

    private static readonly TimeSpan MaxWait = TimeSpan.FromHours(6);

    /// <summary>Queues an object for deletion (once per key), in the caller's transaction if there is one.</summary>
    public static async Task EnqueueAsync(PreppaDbContext db, string objectKey, CancellationToken cancellationToken) =>
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO receipt_deletions (object_key, attempts, next_attempt_at, created_at)
            VALUES ({objectKey}, 0, now(), now())
            ON CONFLICT (object_key) DO NOTHING
            """, cancellationToken);

    /// <summary>Whether a receipt row (of any cook) holds the object: such an object is never deleted on its own.</summary>
    public static Task<bool> IsHeldAsync(PreppaDbContext db, string objectKey, CancellationToken cancellationToken) =>
        db.PaymentReceipts.IgnoreQueryFilters().AnyAsync(receipt => receipt.ObjectKey == objectKey, cancellationToken);

    /// <summary>Deletes every receipt uploaded more than 90 days ago, in batches; returns how many. Idempotent.</summary>
    public async Task<int> PurgeExpiredAsync(CancellationToken cancellationToken, IReadOnlyCollection<long>? cookIds = null)
    {
        var cutoff = clock.GetUtcNow() - Keep;
        return await DeleteAsync(
            db.PaymentReceipts.IgnoreQueryFilters().Where(receipt => receipt.CreatedAt < cutoff
                && (cookIds == null || cookIds.Contains(receipt.CookId))),
            cancellationToken);
    }

    /// <summary>
    /// A customer's personal data is erased (<c>CustomerEraser</c>): every receipt of their profiles goes now, row and
    /// object, in the caller's transaction.
    /// </summary>
    public static async Task ForgetAsync(PreppaDbContext db, IReadOnlyCollection<long> cookCustomerIds, CancellationToken cancellationToken)
    {
        var receipts = db.PaymentReceipts.IgnoreQueryFilters().Where(receipt => cookCustomerIds.Contains(receipt.CookCustomerId));
        foreach (var objectKey in await receipts.Select(receipt => receipt.ObjectKey).ToListAsync(cancellationToken))
        {
            await EnqueueAsync(db, objectKey, cancellationToken);
        }

        await receipts.ExecuteDeleteAsync(cancellationToken);
    }

    /// <summary>Deletes the queued objects that are due; returns how many were deleted. Safe to run in parallel.</summary>
    public async Task<int> ProcessDeletionsAsync(CancellationToken cancellationToken, IReadOnlyCollection<long>? cookIds = null)
    {
        var now = clock.GetUtcNow();
        var prefixes = cookIds?.Select(id => $"{id}/").ToList();
        var due = await db.ReceiptDeletions.AsNoTracking()
            .Where(row => row.NextAttemptAt <= now)
            .OrderBy(row => row.NextAttemptAt).ThenBy(row => row.Id)
            .Take(DeletionsPerRun)
            .ToListAsync(cancellationToken);
        if (prefixes is not null)
        {
            due = [.. due.Where(row => prefixes.Any(prefix => row.ObjectKey.StartsWith(prefix, StringComparison.Ordinal)))];
        }

        var deleted = 0;
        foreach (var row in due)
        {
            try
            {
                // Held: queued after a failed upload whose commit was still running then, and went through.
                var held = await IsHeldAsync(db, row.ObjectKey, cancellationToken);
                if (!held)
                {
                    await files.DeleteAsync(row.ObjectKey, cancellationToken);
                }

                await db.ReceiptDeletions.Where(item => item.Id == row.Id).ExecuteDeleteAsync(cancellationToken);
                deleted += held ? 0 : 1;
            }
            catch (Exception error) when (error is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                var attempts = row.Attempts + 1;
                var wait = TimeSpan.FromMinutes(Math.Min(MaxWait.TotalMinutes, Math.Pow(2, Math.Min(attempts, 20))));
                await db.ReceiptDeletions.Where(item => item.Id == row.Id).ExecuteUpdateAsync(
                    set => set.SetProperty(item => item.Attempts, attempts)
                        .SetProperty(item => item.NextAttemptAt, now + wait)
                        .SetProperty(item => item.LastError, error.GetType().Name),
                    cancellationToken);

                // Only the type: never the key or the message.
                logger.LogWarning("Receipt object delete failed ({ExceptionType}, attempt {Attempts}); retried later.", error.GetType().Name, attempts);
            }
        }

        return deleted;
    }

    private async Task<int> DeleteAsync(IQueryable<PaymentReceipt> receipts, CancellationToken cancellationToken)
    {
        var total = 0;
        while (true)
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var batch = await receipts.OrderBy(receipt => receipt.Id).Take(BatchSize)
                .Select(receipt => new { receipt.Id, receipt.ObjectKey })
                .ToListAsync(cancellationToken);
            if (batch.Count == 0)
            {
                return total;
            }

            foreach (var row in batch)
            {
                await EnqueueAsync(db, row.ObjectKey, cancellationToken);
            }

            var ids = batch.Select(row => row.Id).ToList();
            total += await db.PaymentReceipts.IgnoreQueryFilters()
                .Where(receipt => ids.Contains(receipt.Id)).ExecuteDeleteAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            if (batch.Count < BatchSize)
            {
                return total;
            }
        }
    }
}
