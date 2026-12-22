using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Preppa.Domain;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Infrastructure.Backups;

/// <summary>What a backup run did.</summary>
public sealed record BackupResult(string FileName, bool Created, IReadOnlyList<string> Deleted);

/// <summary>
/// Encrypted database backups in <see cref="BackupOptions.Directory"/> (SPEC NightlyBackup): <c>pg_dump | age</c>
/// into a <c>.tmp</c> file, renamed when complete (a crash never leaves a file that looks whole), mode 640 (the host directory's setgid group
/// <c>preppa</c> may read it for <c>scp</c>; the content is encrypted); then the
/// retention (<see cref="BackupRetention"/>). One nightly file per Tashkent date: a second run that day keeps it.
/// </summary>
public sealed class DatabaseBackups(
    IOptions<BackupOptions> options,
    IOptions<ConnectionStringOptions> connection,
    IBackupTools tools,
    TimeProvider time,
    ILogger<DatabaseBackups> logger,
    IBackupOffsiteStore offsite)
{
    /// <summary>Partial files a crashed run left behind are removed after this.</summary>
    public static readonly TimeSpan PartialFileAge = TimeSpan.FromHours(6);

    /// <summary>
    /// How far back <see cref="UploadWithEarlierAsync"/> looks. Not the retention: a server that kept its files for longer
    /// than the bucket's lifecycle rule (30 days) would upload again what the rule has just removed.
    /// </summary>
    public static readonly TimeSpan UploadWindow = TimeSpan.FromDays(7);

    public BackupOptions Options => options.Value;

    public bool IsConfigured => options.Value.IsConfigured;

    public async Task<BackupResult> CreateAsync(BackupKind kind, string? label, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (!settings.IsConfigured)
        {
            throw new BackupFailedException("Backup:AgeRecipient is not set");
        }

        if (!BackupOptions.IsAgeRecipient(settings.AgeRecipient))
        {
            throw new BackupFailedException("Backup:AgeRecipient is not an age public key (age1…)");
        }

        Directory.CreateDirectory(settings.Directory);
        var now = time.GetUtcNow();
        var name = kind == BackupKind.Nightly
            ? BackupFiles.NightlyName(TashkentTime.Today(now))
            : BackupFiles.PreDeployName(now, label ?? "manual");
        var path = Path.Combine(settings.Directory, name);
        var created = false;
        if (!File.Exists(path))
        {
            var partial = path + BackupFiles.PartialSuffix;
            try
            {
                await tools.DumpEncryptedAsync(connection.Value.Postgres, settings, partial, cancellationToken);
                if (!File.Exists(partial) || new FileInfo(partial).Length == 0)
                {
                    throw new BackupFailedException("the encrypted dump is empty");
                }

                if (!OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(partial, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead);
                }

                File.Move(partial, path);
                created = true;
            }
            catch
            {
                File.Delete(partial);
                throw;
            }
        }

        var deleted = Prune(settings, now);
        logger.LogInformation(
            "Backup {File}: {State}; {Deleted} old backups deleted.", name, created ? "created" : "already there", deleted.Count);
        return new BackupResult(name, created, deleted);
    }

    /// <summary>Copies a backup to the second location; does nothing while it is off.</summary>
    public Task MirrorAsync(string fileName, CancellationToken cancellationToken) =>
        options.Value.Mirror.IsEnabled
            ? tools.MirrorAsync(Path.Combine(options.Value.Directory, fileName), options.Value, cancellationToken)
            : Task.CompletedTask;

    /// <summary>
    /// Uploads a backup to the private R2 backups bucket (owner 2026-12-16); does nothing while
    /// <c>Backup:Offsite:Bucket</c> is empty. The local file stays either way.
    /// </summary>
    public Task UploadAsync(string fileName, CancellationToken cancellationToken) =>
        options.Value.Offsite.IsEnabled
            ? offsite.UploadAsync(Path.Combine(options.Value.Directory, fileName), cancellationToken)
            : Task.CompletedTask;

    /// <summary>
    /// <see cref="UploadAsync"/> for this backup, then for the earlier ones of the last week, newest first: a night R2 was
    /// down or a deploy's failed upload is made up for (one already in the bucket stays as it is). The first failure ends
    /// it, the rest waits for the next run: an R2 that does not answer takes half an hour to give up on one file.
    /// </summary>
    public async Task UploadWithEarlierAsync(string fileName, CancellationToken cancellationToken)
    {
        if (!UploadsOffsite)
        {
            return;
        }

        await UploadAsync(fileName, cancellationToken);
        var since = time.GetUtcNow() - UploadWindow;
        foreach (var earlier in List().Where(file => file.Name != fileName && file.TakenAt >= since).Reverse())
        {
            await UploadAsync(earlier.Name, cancellationToken);
        }
    }

    public bool UploadsOffsite => options.Value.Offsite.IsEnabled;

    /// <summary>The backups now in the directory, oldest first.</summary>
    public IReadOnlyList<BackupFile> List()
    {
        var directory = options.Value.Directory;
        if (!Directory.Exists(directory))
        {
            return [];
        }

        return Directory.EnumerateFiles(directory)
            .Select(file => BackupFiles.Parse(Path.GetFileName(file)))
            .OfType<BackupFile>()
            .OrderBy(file => file.TakenAt)
            .ToList();
    }

    /// <summary>When the newest backup file was written (its file time), or null without any.</summary>
    public DateTimeOffset? NewestWrittenAt()
    {
        var files = List();
        return files.Count == 0
            ? null
            : files.Max(file => new DateTimeOffset(File.GetLastWriteTimeUtc(Path.Combine(options.Value.Directory, file.Name)), TimeSpan.Zero));
    }

    private List<string> Prune(BackupOptions settings, DateTimeOffset now)
    {
        var deleted = new List<string>();
        foreach (var file in BackupRetention.ToDelete(List(), now, settings.RetentionDays))
        {
            File.Delete(Path.Combine(settings.Directory, file.Name));
            deleted.Add(file.Name);
        }

        foreach (var partial in Directory.EnumerateFiles(settings.Directory, "*" + BackupFiles.PartialSuffix))
        {
            if (now - File.GetLastWriteTimeUtc(partial) > PartialFileAge)
            {
                File.Delete(partial);
                deleted.Add(Path.GetFileName(partial));
            }
        }

        return deleted;
    }
}
