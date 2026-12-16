using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Preppa.Infrastructure.Backups;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Infrastructure.Tests.Backups;

// Linux only: the backups run in the Linux API container (file modes, shell stand-ins).

/// <summary>
/// The backup directory: a finished backup only (written as <c>.tmp</c>, renamed), mode 640, one nightly file per date,
/// the retention after each run, and the second location only when configured. Real pg_dump and age are exercised in
/// CI's compose smoke test (backup → decrypt → <c>pg_restore</c>); here they are shell stand-ins.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("linux")]
public sealed class DatabaseBackupsTests : IDisposable
{
    public const string Recipient = "age1ql3z7hjy54pw3hyww5ayyfg7zqgvc7w3j2elw8zmrj2kg5sfn9aqmcac8p";

    private readonly string _directory = Directory.CreateTempSubdirectory("preppa-backups-").FullName;
    private readonly Clock _time = new(new DateTimeOffset(2026, 12, 12, 22, 30, 0, TimeSpan.Zero));
    private readonly FakeTools _tools = new();

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private DatabaseBackups Backups(string mirrorTarget = "") => new(
        Options.Create(new BackupOptions { Directory = _directory, AgeRecipient = Recipient, Mirror = { Target = mirrorTarget } }),
        Options.Create(new ConnectionStringOptions { Postgres = "Host=db;Database=d;Username=u;Password=secret" }),
        _tools,
        _time,
        NullLogger<DatabaseBackups>.Instance,
        new NoBackupOffsiteStore());

    [Fact]
    public async Task Nightly_WritesOneFilePerDate_ReadableByTheGroupOnly()
    {
        var first = await Backups().CreateAsync(BackupKind.Nightly, null, CancellationToken.None);
        Assert.True(first.Created);
        Assert.Equal("preppa-nightly-2026-12-13.dump.age", first.FileName);
        var path = Path.Combine(_directory, first.FileName);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead, File.GetUnixFileMode(path));
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));

        var again = await Backups().CreateAsync(BackupKind.Nightly, null, CancellationToken.None);
        Assert.False(again.Created);
        Assert.Equal(1, _tools.Dumps);
    }

    [Fact]
    public async Task FailedDump_LeavesNoFile()
    {
        _tools.FailDump = true;
        var error = await Assert.ThrowsAsync<BackupFailedException>(() => Backups().CreateAsync(BackupKind.Nightly, null, CancellationToken.None));
        Assert.Equal("pg_dump exited 1: connection refused", error.Problem);
        Assert.Empty(Directory.GetFiles(_directory));
    }

    [Fact]
    public async Task EmptyDump_IsAFailure()
    {
        _tools.Content = [];
        await Assert.ThrowsAsync<BackupFailedException>(() => Backups().CreateAsync(BackupKind.Nightly, null, CancellationToken.None));
        Assert.Empty(Directory.GetFiles(_directory));
    }

    [Fact]
    public async Task EachRun_DeletesBackupsOlderThanSevenDays()
    {
        for (var day = 0; day < 10; day++)
        {
            await Backups().CreateAsync(BackupKind.Nightly, null, CancellationToken.None);
            await Backups().CreateAsync(BackupKind.PreDeploy, "abc1234", CancellationToken.None);
            _time.Advance(TimeSpan.FromDays(1));
        }

        var nightly = Directory.GetFiles(_directory, "preppa-nightly-*").Select(Path.GetFileName).Order().ToList();
        Assert.Equal(7, nightly.Count); // the last 7 days: the 16th to the 22nd
        Assert.Equal("preppa-nightly-2026-12-16.dump.age", nightly[0]);
        Assert.Equal(8, Directory.GetFiles(_directory, "preppa-predeploy-*").Length); // taken at the same minute: exactly 7 days old stays
    }

    [Fact]
    public async Task OldPartialFiles_AreRemoved()
    {
        var partial = Path.Combine(_directory, "preppa-nightly-2026-12-01.dump.age.tmp");
        await File.WriteAllTextAsync(partial, "half", CancellationToken.None);
        File.SetLastWriteTimeUtc(partial, _time.GetUtcNow().UtcDateTime.AddDays(-1));

        await Backups().CreateAsync(BackupKind.Nightly, null, CancellationToken.None);
        Assert.False(File.Exists(partial));
    }

    [Fact]
    public async Task Mirror_RunsOnlyWhenConfigured()
    {
        var result = await Backups().CreateAsync(BackupKind.Nightly, null, CancellationToken.None);
        await Backups().MirrorAsync(result.FileName, CancellationToken.None);
        Assert.Empty(_tools.Mirrored);

        await Backups("backup@100.64.0.7:").MirrorAsync(result.FileName, CancellationToken.None);
        Assert.Equal([Path.Combine(_directory, result.FileName)], _tools.Mirrored);
    }

    [Fact]
    public async Task WithoutARecipient_TheBackupRefuses()
    {
        var backups = new DatabaseBackups(
            Options.Create(new BackupOptions { Directory = _directory }), Options.Create(new ConnectionStringOptions()),
            _tools, _time, NullLogger<DatabaseBackups>.Instance, new NoBackupOffsiteStore());
        Assert.False(backups.IsConfigured);
        await Assert.ThrowsAsync<BackupFailedException>(() => backups.CreateAsync(BackupKind.PreDeploy, "x", CancellationToken.None));
    }

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class FakeTools : IBackupTools
    {
        public byte[] Content { get; set; } = [1, 2, 3];

        public bool FailDump { get; set; }

        public int Dumps { get; private set; }

        public List<string> Mirrored { get; } = [];

        public async Task DumpEncryptedAsync(string connectionString, BackupOptions options, string outputPath, CancellationToken cancellationToken)
        {
            Dumps++;
            await File.WriteAllBytesAsync(outputPath, Content, cancellationToken);
            if (FailDump)
            {
                throw new BackupFailedException("pg_dump exited 1: connection refused");
            }
        }

        public Task MirrorAsync(string path, BackupOptions options, CancellationToken cancellationToken)
        {
            Mirrored.Add(path);
            return Task.CompletedTask;
        }
    }
}
