using Hangfire;
using Oshpazim.Infrastructure.Receipts;

namespace Oshpazim.Api.Deadlines;

/// <summary>
/// PurgeExpiredReceipts (SPEC "Background job'lar", step 16), daily 04:30 Tashkent: receipts uploaded more than 90 days
/// ago are deleted (the row now, the R2 object through the <c>receipt_deletions</c> queue). Runs twice: nothing changes.
/// </summary>
public sealed class PurgeExpiredReceiptsJob(ReceiptRetention retention, ILogger<PurgeExpiredReceiptsJob> logger)
{
    public const string Id = "purge-expired-receipts";

    /// <summary>04:30 Asia/Tashkent (+05:00) is 23:30 UTC.</summary>
    public const string Cron = "30 23 * * *";

    [AutomaticRetry(Attempts = 3)]
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var purged = await retention.PurgeExpiredAsync(cancellationToken);
        logger.LogInformation("Expired payment receipts purged: {Receipts}.", purged);
    }
}

/// <summary>ReceiptDeletions, every 10 minutes: deletes the queued receipt objects from R2 (retried with a growing wait).</summary>
public sealed class ReceiptDeletionsJob(ReceiptRetention retention)
{
    public const string Id = "receipt-deletions";

    public const string Cron = "*/10 * * * *";

    [AutomaticRetry(Attempts = 0)]
    [DisableConcurrentExecution(timeoutInSeconds: 60)]
    public Task RunAsync(CancellationToken cancellationToken) => retention.ProcessDeletionsAsync(cancellationToken);
}
