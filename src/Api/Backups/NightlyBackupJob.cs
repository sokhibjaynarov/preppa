using System.Globalization;
using Hangfire;
using Oshpazim.Api.Owner;
using Oshpazim.Domain;
using Oshpazim.Infrastructure.Backups;

namespace Oshpazim.Api.Backups;

/// <summary>
/// NightlyBackup (SPEC "Background job'lar"), 03:30 Tashkent: an age-encrypted <c>pg_dump</c> in the backup directory
/// (7 days kept), then a copy to the second location when <c>Backup:Mirror:Target</c> is set. A failed backup alerts
/// the owners once per Tashkent date (<c>owner.backup_failed</c>); a failed copy at most every 6 hours
/// (<c>owner.backup_mirror_failed</c>); either fails the run, so the Monitoring page shows it. Off (does nothing) while
/// <c>Backup:AgeRecipient</c> is empty: local and test stacks.
/// </summary>
public sealed class NightlyBackupJob(IServiceScopeFactory scopes, TimeProvider time, ILogger<NightlyBackupJob> logger)
{
    public const string Id = "nightly-backup";

    /// <summary>03:30 Asia/Tashkent (+05:00) is 22:30 UTC.</summary>
    public const string Cron = "30 22 * * *";

    public const string MirrorThrottleKey = "backup:mirror";

    public static readonly TimeSpan MirrorAlertInterval = TimeSpan.FromHours(6);

    /// <summary>Longer than a day: the per-date key already makes the failure alert once per date.</summary>
    public static readonly TimeSpan FailureAlertInterval = TimeSpan.FromDays(2);

    [AutomaticRetry(Attempts = 0)]
    [DisableConcurrentExecution(timeoutInSeconds: 1800)]
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        if (await RunOnceAsync(null, cancellationToken) is { } problem)
        {
            throw new BackupFailedException(problem);
        }
    }

    /// <param name="onlyOwnerTelegramIds">Only these owners hear about it (tests); null: every owner.</param>
    /// <returns>The problem (safe to show), or null when the backup (and its copy) went well or backups are off.</returns>
    public async Task<string?> RunOnceAsync(IReadOnlyCollection<long>? onlyOwnerTelegramIds, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var backups = services.GetRequiredService<DatabaseBackups>();
        if (!backups.IsConfigured)
        {
            return null;
        }

        var date = TashkentTime.Today(time.GetUtcNow()).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        BackupResult result;
        try
        {
            result = await backups.CreateAsync(BackupKind.Nightly, null, cancellationToken);
        }
        catch (Exception exception) when (exception is BackupFailedException or IOException or UnauthorizedAccessException)
        {
            var problem = exception is BackupFailedException failed ? failed.Problem : $"{exception.GetType().Name}: {exception.Message}";
            var alerted = await ThrottledOwnerAlert.SendAsync(
                services, $"backup:failed:{date}", FailureAlertInterval, "owner.backup_failed", onlyOwnerTelegramIds, cancellationToken,
                ("date", date), ("problem", problem));
            logger.LogError("Nightly backup failed: {Problem}; owners alerted now: {Alerted}.", problem, alerted);
            return problem;
        }

        try
        {
            await backups.MirrorAsync(result.FileName, cancellationToken);
        }
        catch (BackupFailedException exception)
        {
            var alerted = await ThrottledOwnerAlert.SendAsync(
                services, MirrorThrottleKey, MirrorAlertInterval, "owner.backup_mirror_failed", onlyOwnerTelegramIds, cancellationToken,
                ("problem", exception.Problem));
            logger.LogError("Backup copy to the second location failed: {Problem}; owners alerted now: {Alerted}.", exception.Problem, alerted);
            return "mirror: " + exception.Problem;
        }

        return null;
    }
}
