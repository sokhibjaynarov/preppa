using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Oshpazim.Domain.Finance;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Infrastructure.Receipts;

/// <summary>
/// Receipt retention (SPEC "Karta cheki" → "Maxfiylik va saqlash muddati"). A receipt row is deleted 90 days after the
/// upload; its R2 object is deleted through <c>receipt_deletions</c>, an outbox queued in the same transaction as the row
/// delete: <see cref="ProcessDeletionsAsync"/> deletes each object, retries with a growing wait on an R2 error, and
/// counts a missing object as done. The payment and the ledger stay. Platform code across cooks (the tenant filter is
/// ignored); <c>cookIds</c> narrows a run to some cooks (tests).
/// </summary>
public sealed class ReceiptRetention(OshpazimDbContext db, ReceiptFiles files, TimeProvider clock, ILogger<ReceiptRetention> logger)
{
    public static readonly TimeSpan Keep = TimeSpan.FromDays(90);

    public const int BatchSize = 500;

    public const int DeletionsPerRun = 200;

    private static readonly TimeSpan MaxWait = TimeSpan.FromHours(6);

    /// <summary>Queues an object for deletion (once per key), in the caller's transaction if there is one.</summary>
    public static async Task EnqueueAsync(OshpazimDbContext db, string objectKey, CancellationToken cancellationToken) =>
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO receipt_deletions (object_key, attempts, next_attempt_at, created_at)
            VALUES ({objectKey}, 0, now(), now())
            ON CONFLICT (object_key) DO NOTHING
            """, cancellationToken);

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
    /// A customer's personal data is erased: every receipt of the user (at every cook) goes now, row and object. The
    /// erasure flow itself does not exist yet (SPEC); it calls this when it is built.
    /// </summary>
    public async Task<int> ForgetCustomerAsync(long userId, CancellationToken cancellationToken)
    {
        var profiles = db.CookCustomers.IgnoreQueryFilters().Where(profile => profile.UserId == userId).Select(profile => profile.Id);
        return await DeleteAsync(
            db.PaymentReceipts.IgnoreQueryFilters().Where(receipt => receipt.UploadedBy == userId || profiles.Contains(receipt.CookCustomerId)),
            cancellationToken);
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
                await files.DeleteAsync(row.ObjectKey, cancellationToken);
                await db.ReceiptDeletions.Where(item => item.Id == row.Id).ExecuteDeleteAsync(cancellationToken);
                deleted++;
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
