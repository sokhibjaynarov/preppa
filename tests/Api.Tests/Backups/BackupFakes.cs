using System.Collections.Concurrent;
using Preppa.Infrastructure.Backups;

namespace Preppa.Api.Tests.Backups;

/// <summary>pg_dump | age and rsync stand-ins: a dump is three bytes; either step can fail like the real tool.</summary>
internal sealed class FakeBackupTools : IBackupTools
{
    public bool FailDump { get; set; }

    public bool FailMirror { get; set; }

    public int Dumps { get; private set; }

    public async Task DumpEncryptedAsync(string connectionString, BackupOptions options, string outputPath, CancellationToken cancellationToken)
    {
        Dumps++;
        if (FailDump)
        {
            throw new BackupFailedException("pg_dump exited 1: connection refused");
        }

        await File.WriteAllBytesAsync(outputPath, [1, 2, 3], cancellationToken);
    }

    public Task MirrorAsync(string path, BackupOptions options, CancellationToken cancellationToken) =>
        FailMirror ? throw new BackupFailedException("rsync exited 255: no route to host") : Task.CompletedTask;
}

/// <summary>The R2 backups bucket stand-in: records each uploaded path, or fails like a token without the bucket.</summary>
internal sealed class FakeBackupOffsite : IBackupOffsiteStore
{
    public const string Forbidden = "R2 upload failed: 403 AccessDenied";

    public bool Fail { get; set; }

    /// <summary>Takes the upload and never ends it, like an R2 (or a route to it) that accepts and stays silent.</summary>
    public bool Silent { get; set; }

    public int Attempts => _attempts;

    public ConcurrentQueue<string> Uploaded { get; } = new();

    private int _attempts;

    public async Task UploadAsync(string path, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _attempts);
        if (Fail)
        {
            throw new BackupFailedException(Forbidden);
        }

        if (Silent)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }

        Uploaded.Enqueue(path);
    }
}
