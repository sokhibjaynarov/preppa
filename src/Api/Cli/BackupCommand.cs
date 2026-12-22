using Preppa.Infrastructure.Backups;

namespace Preppa.Api.Cli;

/// <summary>
/// <c>backup [--label &lt;commit&gt;]</c>: the deploy's backup before anything changes (BOSHLASH-2 §2 "har bir
/// deploy'dan oldin baza zaxiralanadi"); the same pg_dump + age and directory as NightlyBackup, a
/// <c>predeploy</c> file name, uploaded to the R2 backups bucket when one is set. Exit 1 when the backup fails:
/// <c>update.sh</c> then stops. A failed upload only warns (exit 0): the local copy is there, the next nightly run
/// uploads it, and an R2 outage must not block a deploy.
/// </summary>
public static class BackupCommand
{
    public const string Name = "backup";

    public static async Task<int> RunAsync(IServiceProvider services, string[] args, CancellationToken cancellationToken)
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

        try
        {
            await backups.UploadAsync(result.FileName, cancellationToken);
            Console.WriteLine($"backup {result.FileName} uploaded to R2");
        }
        catch (BackupFailedException exception)
        {
            Console.Error.WriteLine($"warning: backup {result.FileName} was not uploaded to R2: {exception.Problem} (the local copy is kept; the nightly backup tries again)");
        }

        return 0;
    }
}
