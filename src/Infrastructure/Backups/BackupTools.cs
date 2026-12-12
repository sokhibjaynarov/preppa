using System.Diagnostics;
using System.Globalization;
using System.Text;
using Npgsql;

namespace Oshpazim.Infrastructure.Backups;

/// <summary>A backup step failed. The message is safe for owners and logs: a tool, its exit code, its first error line.</summary>
public sealed class BackupFailedException(string problem, Exception? inner = null) : Exception(problem, inner)
{
    public string Problem => Message;
}

/// <summary>The external tools a backup runs (tests replace them).</summary>
public interface IBackupTools
{
    /// <summary><c>pg_dump --format=custom</c> of the database, piped into <c>age -r &lt;recipient&gt;</c>, written to <paramref name="outputPath"/>.</summary>
    Task DumpEncryptedAsync(string connectionString, BackupOptions options, string outputPath, CancellationToken cancellationToken);

    /// <summary>Copies one file to the second location (rsync over SSH).</summary>
    Task MirrorAsync(string path, BackupOptions options, CancellationToken cancellationToken);
}

/// <summary>
/// pg_dump, age and rsync as child processes. The database password goes in <c>PGPASSWORD</c> (never on a command
/// line, where <c>ps</c> would show it); a failure keeps only the tool's first stderr line.
/// </summary>
public sealed class ProcessBackupTools : IBackupTools
{
    private const int MaxErrorLength = 200;

    public async Task DumpEncryptedAsync(string connectionString, BackupOptions options, string outputPath, CancellationToken cancellationToken)
    {
        var connection = new NpgsqlConnectionStringBuilder(connectionString);
        var dump = new ProcessStartInfo(options.PgDumpPath)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            ArgumentList = { "--format=custom", "--no-password" },
        };
        dump.Environment["PGHOST"] = connection.Host;
        dump.Environment["PGPORT"] = connection.Port.ToString(CultureInfo.InvariantCulture);
        dump.Environment["PGDATABASE"] = connection.Database;
        dump.Environment["PGUSER"] = connection.Username;
        dump.Environment["PGPASSWORD"] = connection.Password;
        dump.Environment["PGAPPNAME"] = "oshpazim-backup";

        var encrypt = new ProcessStartInfo(options.AgePath)
        {
            RedirectStandardInput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            ArgumentList = { "--encrypt", "--recipient", options.AgeRecipient, "--output", outputPath },
        };

        using var ageProcess = Start(encrypt, "age");
        Process started;
        try
        {
            started = Start(dump, "pg_dump");
        }
        catch
        {
            Kill(ageProcess);
            throw;
        }

        using var dumpProcess = started;
        var dumpErrors = dumpProcess.StandardError.ReadToEndAsync(cancellationToken);
        var ageErrors = ageProcess.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            await using (var input = ageProcess.StandardInput.BaseStream)
            {
                await dumpProcess.StandardOutput.BaseStream.CopyToAsync(input, cancellationToken);
            }

            await dumpProcess.WaitForExitAsync(cancellationToken);
            await ageProcess.WaitForExitAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException)
        {
            Kill(dumpProcess);
            Kill(ageProcess);
            if (exception is OperationCanceledException)
            {
                throw;
            }

            await WaitQuietlyAsync(dumpProcess, ageProcess);
            throw new BackupFailedException(
                $"pipe: {exception.GetType().Name}; pg_dump: {FirstLine(await dumpErrors)}; age: {FirstLine(await ageErrors)}", exception);
        }

        if (dumpProcess.ExitCode != 0)
        {
            throw new BackupFailedException($"pg_dump exited {dumpProcess.ExitCode.ToString(CultureInfo.InvariantCulture)}: {FirstLine(await dumpErrors)}");
        }

        if (ageProcess.ExitCode != 0)
        {
            throw new BackupFailedException($"age exited {ageProcess.ExitCode.ToString(CultureInfo.InvariantCulture)}: {FirstLine(await ageErrors)}");
        }
    }

    public async Task MirrorAsync(string path, BackupOptions options, CancellationToken cancellationToken)
    {
        var ssh = string.Join(' ',
            "ssh", "-i", options.Mirror.SshKeyFile,
            "-o", "UserKnownHostsFile=" + options.Mirror.KnownHostsFile,
            "-o", "StrictHostKeyChecking=yes", "-o", "BatchMode=yes", "-o", "ConnectTimeout=20");
        var rsync = new ProcessStartInfo(options.RsyncPath)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            ArgumentList = { "--timeout=300", "--chmod=F600", "-e", ssh, path, options.Mirror.Target },
        };
        using var process = Start(rsync, "rsync");
        var errors = process.StandardError.ReadToEndAsync(cancellationToken);
        _ = process.StandardOutput.ReadToEndAsync(cancellationToken);
        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            Kill(process);
            throw;
        }

        if (process.ExitCode != 0)
        {
            throw new BackupFailedException($"rsync exited {process.ExitCode.ToString(CultureInfo.InvariantCulture)}: {FirstLine(await errors)}");
        }
    }

    private static Process Start(ProcessStartInfo info, string tool)
    {
        try
        {
            return Process.Start(info) ?? throw new BackupFailedException($"{tool} did not start");
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            throw new BackupFailedException($"{tool} is not installed ({exception.NativeErrorCode.ToString(CultureInfo.InvariantCulture)})", exception);
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // Already gone.
        }
    }

    private static async Task WaitQuietlyAsync(params Process[] processes)
    {
        foreach (var process in processes)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                // Killed; its stderr is whatever it wrote so far.
            }
        }
    }

    internal static string FirstLine(string text)
    {
        var line = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "no error text";
        return line.Length <= MaxErrorLength ? line : new StringBuilder(line, 0, MaxErrorLength, MaxErrorLength + 1).Append('…').ToString();
    }
}
