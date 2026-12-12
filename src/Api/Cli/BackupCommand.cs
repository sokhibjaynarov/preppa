using Oshpazim.Infrastructure.Backups;

namespace Oshpazim.Api.Cli;

/// <summary>
/// <c>backup [--label &lt;commit&gt;]</c>: the deploy's backup before anything changes (BOSHLASH-2 §2 "har bir
/// deploy'dan oldin baza zaxiralanadi"); the same pg_dump + age and directory as NightlyBackup, a
/// <c>predeploy</c> file name. Exit 1 when it fails: <c>update.sh</c> then stops.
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

        try
        {
            var result = await services.GetRequiredService<DatabaseBackups>().CreateAsync(BackupKind.PreDeploy, label, cancellationToken);
            Console.WriteLine($"backup {result.FileName} written; {result.Deleted.Count} old backups deleted");
            return 0;
        }
        catch (BackupFailedException exception)
        {
            Console.Error.WriteLine($"backup failed: {exception.Problem}");
            return 1;
        }
    }
}
