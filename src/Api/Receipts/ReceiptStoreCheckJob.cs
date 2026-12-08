using System.Globalization;
using System.Security.Cryptography;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Owner;
using Oshpazim.Api.Telegram;
using Oshpazim.Api.Telegram.Platform;
using Oshpazim.Infrastructure.Images;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Receipts;

namespace Oshpazim.Api.Receipts;

/// <summary>
/// ReceiptStoreCheck, every 10 minutes: the private receipts bucket is written, read back and deleted with a small probe
/// object, and the <c>receipt_deletions</c> queue is checked for objects stuck there for a day. A problem alerts the owners
/// (<c>owner.receipts_unavailable</c>, at most once per <see cref="AlertInterval"/>) and fails the job, so the Monitoring
/// page shows it with its cause. Without it a token that lacks the receipts bucket (2026-12-08: 403 AccessDenied) is found
/// only by the first customer who sends a receipt. Nothing runs when receipts are not configured.
/// </summary>
public sealed class ReceiptStoreCheckJob(IServiceScopeFactory scopes, TimeProvider time, ILogger<ReceiptStoreCheckJob> logger)
{
    public const string Id = "receipt-store-check";

    public const string Cron = "*/10 * * * *";

    /// <summary>Probe objects live under this prefix (the bucket's lifecycle rule removes any a crash leaves behind).</summary>
    public const string ProbePrefix = "_probe/";

    public const string ThrottleKey = "receipts:store";

    public static readonly TimeSpan AlertInterval = TimeSpan.FromHours(6);

    /// <summary>A queued deletion older than this means deleting from R2 keeps failing.</summary>
    public static readonly TimeSpan DeletionsStuckAfter = TimeSpan.FromDays(1);

    [AutomaticRetry(Attempts = 0)]
    [DisableConcurrentExecution(timeoutInSeconds: 120)]
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        if (await RunOnceAsync(null, cancellationToken) is { } problem)
        {
            // Failed, so the Monitoring page's job list shows the cause.
            throw new ReceiptStoreUnhealthyException(problem);
        }
    }

    /// <param name="onlyOwnerTelegramIds">Only these owners hear about it (tests: every owner gets every alert); null: every owner.</param>
    /// <returns>The problem found (safe to show: operation and S3 code, never a bucket or key), or null when all is well.</returns>
    public async Task<string?> RunOnceAsync(IReadOnlyCollection<long>? onlyOwnerTelegramIds, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        if (!services.GetRequiredService<ReceiptFiles>().IsConfigured)
        {
            return null;
        }

        var problem = await ProbeAsync(services.GetRequiredService<IReceiptStore>(), cancellationToken)
            ?? await StuckDeletionsAsync(services.GetRequiredService<OshpazimDbContext>(), cancellationToken);
        if (problem is null)
        {
            return null;
        }

        var alerted = await AlertAsync(services, problem, onlyOwnerTelegramIds, cancellationToken);
        logger.LogError("Receipt storage check failed: {Problem}; owners alerted now: {Alerted}.", problem, alerted);
        return problem;
    }

    private static async Task<string?> ProbeAsync(IReceiptStore store, CancellationToken cancellationToken)
    {
        var key = $"{ProbePrefix}{Guid.CreateVersion7():N}";
        var content = RandomNumberGenerator.GetBytes(16);
        var step = "Put";
        try
        {
            await store.PutAsync(key, content, cancellationToken);
            step = "Get";
            var read = await store.GetAsync(key, cancellationToken);
            if (read is null || !read.AsSpan().SequenceEqual(content))
            {
                return "Get: the probe object did not come back";
            }

            step = "Delete";
            await store.DeleteAsync(key, cancellationToken);
            return null;
        }
        catch (ImageStoreUnavailableException error)
        {
            return $"{step}: {error.Cause}";
        }
    }

    private async Task<string?> StuckDeletionsAsync(OshpazimDbContext db, CancellationToken cancellationToken)
    {
        var before = time.GetUtcNow() - DeletionsStuckAfter;
        var stuck = await db.ReceiptDeletions.CountAsync(row => row.CreatedAt < before, cancellationToken);
        return stuck == 0 ? null : $"Delete: {stuck.ToString(CultureInfo.InvariantCulture)} queued receipt objects older than a day";
    }

    private async Task<bool> AlertAsync(
        IServiceProvider services, string problem, IReadOnlyCollection<long>? onlyOwnerTelegramIds, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<OshpazimDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await AlertThrottles.TryTakeAsync(db, ThrottleKey, time.GetUtcNow(), AlertInterval, cancellationToken))
        {
            return false;
        }

        var alerts = services.GetRequiredService<PlatformAlerts>();
        foreach (var owner in await services.GetRequiredService<OwnerBot>().OwnersAsync(cancellationToken))
        {
            if (onlyOwnerTelegramIds is null || onlyOwnerTelegramIds.Contains(owner.TelegramUserId))
            {
                await alerts.SendAsync(owner.TelegramUserId, owner.Language, "owner.receipts_unavailable", null, null, cancellationToken, ("problem", problem));
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        services.GetRequiredService<AfterCommit>().Run();
        return true;
    }
}

/// <summary>Fails the Hangfire run with the problem as its message (no bucket, no key).</summary>
public sealed class ReceiptStoreUnhealthyException(string problem) : Exception($"Receipt storage: {problem}.");
