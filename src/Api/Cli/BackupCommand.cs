using Preppa.Infrastructure.Backups;

namespace Preppa.Api.Cli;

/// <summary>
/// <c>backup [--label &lt;commit&gt;]</c>: the deploy's backup before anything changes (BOSHLASH-2 §2 "har bir
/// deploy'dan oldin baza zaxiralanadi"); the same pg_dump + age and directory as NightlyBackup, a
/// <c>predeploy</c> file name, uploaded to the R2 backups bucket when one is set. Exit 1 when the backup fails:
/// <c>update.sh</c> then stops. A failed or endless upload only warns (exit 0): the local copy is there, the next nightly
/// run uploads it, and an R2 outage must not block a deploy.
/// </summary>
public static class BackupCommand
{
    public const string Name = "backup";

    /// <summary>
    /// How long a deploy waits for the upload in all. The store's own tries last up to half an hour: right for the night, but
    /// an R2 that takes the connection and stays silent would hold every deploy beyond the 20 minutes of its workflow job.
    /// </summary>
    public static readonly TimeSpan UploadLimit = TimeSpan.FromMinutes(3);

    public static Task<int> RunAsync(IServiceProvider services, string[] args, CancellationToken cancellationToken) =>
        RunAsync(services, args, UploadLimit, cancellationToken);

    public static async Task<int> RunAsync(
        IServiceProvider services, string[] args, TimeSpan uploadLimit, CancellationToken cancellationToken)
    {
        string label;
        switch (args)
        {
            case []:
                label = "manual";
                break;
            case ["--label", var value] when BackupFiles.IsLabel(value):
                label = value;
                break;
            default:
                Console.Error.WriteLine("usage: backup [--label <a-z, 0-9, '-', 1-40 characters>]");
                return 2;
        }

        var backups = services.GetRequiredService<DatabaseBackups>();
        BackupResult result;
        try
        {
            result = await backups.CreateAsync(BackupKind.PreDeploy, label, cancellationToken);
            Console.WriteLine($"backup {result.FileName} written; {result.Deleted.Count} old backups deleted");
        }
        catch (BackupFailedException exception)
        {
            Console.Error.WriteLine($"backup failed: {exception.Problem}");
            return 1;
        }

        if (!backups.UploadsOffsite)
        {
            return 0;
        }

        string problem;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(uploadLimit);
        try
        {
            await backups.UploadAsync(result.FileName, limit.Token);
            Console.WriteLine($"backup {result.FileName} uploaded to R2");
            return 0;
        }
        catch (BackupFailedException exception)
        {
            problem = exception.Problem;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            problem = $"not finished after {uploadLimit.TotalMinutes:0} minutes";
        }

        Console.Error.WriteLine($"warning: backup {result.FileName} was not uploaded to R2: {problem} (the local copy is kept; the nightly backup tries again)");
        return 0;
    }
}
