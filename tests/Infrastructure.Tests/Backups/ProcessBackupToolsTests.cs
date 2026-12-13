using Oshpazim.Infrastructure.Backups;

namespace Oshpazim.Infrastructure.Tests.Backups;

// Linux only: the backups run in the Linux API container (file modes, shell stand-ins).

/// <summary>
/// The pg_dump → age pipe with shell stand-ins for both tools: the dump reaches age's output file whole, the password
/// travels in <c>PGPASSWORD</c> and never on a command line, and a failing tool becomes a <see cref="BackupFailedException"/>
/// with its exit code and first error line.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("linux")]
public sealed class ProcessBackupToolsTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("oshpazim-tools-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private string Script(string name, string body)
    {
        var path = Path.Combine(_directory, name);
        File.WriteAllText(path, "#!/bin/sh\n" + body + "\n");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    private BackupOptions Options(string pgDump, string age) => new()
    {
        AgeRecipient = DatabaseBackupsTests.Recipient,
        PgDumpPath = pgDump,
        AgePath = age,
    };

    // A stand-in age: "--encrypt --recipient R --output FILE", copies stdin to FILE.
    private string Age() => Script("age", """[ "$1" = --encrypt ] && [ "$2" = --recipient ] && [ "$4" = --output ] || exit 9; cat > "$5" """);

    [Fact]
    public async Task Dump_IsPipedIntoAge_WithThePasswordInTheEnvironmentOnly()
    {
        var args = Path.Combine(_directory, "args");
        var pgDump = Script("pg_dump", $"""echo "$@" > "{args}"; printf '%s|%s|%s|%s' "$PGHOST" "$PGDATABASE" "$PGUSER" "$PGPASSWORD"; head -c 300000 /dev/zero""");
        var output = Path.Combine(_directory, "out.age");

        await new ProcessBackupTools().DumpEncryptedAsync(
            "Host=db;Port=5432;Database=oshpazim;Username=app;Password=s3cret", Options(pgDump, Age()), output, CancellationToken.None);

        var bytes = await File.ReadAllBytesAsync(output, CancellationToken.None);
        Assert.Equal(300000 + "db|oshpazim|app|s3cret".Length, bytes.Length);
        Assert.Equal("--format=custom --no-password", (await File.ReadAllTextAsync(args, CancellationToken.None)).Trim());
    }

    [Fact]
    public async Task FailingDump_NamesTheToolAndItsError()
    {
        var pgDump = Script("pg_dump", """echo 'pg_dump: error: connection to server failed' >&2; exit 1""");
        var error = await Assert.ThrowsAsync<BackupFailedException>(() => new ProcessBackupTools().DumpEncryptedAsync(
            "Host=db;Database=d;Username=u;Password=p", Options(pgDump, Age()), Path.Combine(_directory, "out.age"), CancellationToken.None));
        Assert.Equal("pg_dump exited 1: pg_dump: error: connection to server failed", error.Problem);
    }

    [Fact]
    public async Task FailingAge_NamesTheToolAndItsError()
    {
        var pgDump = Script("pg_dump", "head -c 1000000 /dev/zero");
        var age = Script("age", """echo 'age: error: malformed recipient' >&2; exit 1""");
        var error = await Assert.ThrowsAsync<BackupFailedException>(() => new ProcessBackupTools().DumpEncryptedAsync(
            "Host=db;Database=d;Username=u;Password=p", Options(pgDump, age), Path.Combine(_directory, "out.age"), CancellationToken.None));
        Assert.Contains("age: error: malformed recipient", error.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MissingTool_IsAFailureNotACrash()
    {
        var error = await Assert.ThrowsAsync<BackupFailedException>(() => new ProcessBackupTools().DumpEncryptedAsync(
            "Host=db;Database=d;Username=u;Password=p", Options(Path.Combine(_directory, "nope"), Age()),
            Path.Combine(_directory, "out.age"), CancellationToken.None));
        Assert.StartsWith("pg_dump is not installed", error.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Mirror_RunsRsyncOverSshWithTheKnownHostsPinned()
    {
        var args = Path.Combine(_directory, "rsync-args");
        var rsync = Script("rsync", $"""printf '%s\n' "$@" > "{args}" """);
        var options = Options("pg_dump", "age");
        options.RsyncPath = rsync;
        options.Mirror.Target = "backup@100.64.0.7:";

        await new ProcessBackupTools().MirrorAsync("/backups/oshpazim-nightly-2026-12-13.dump.age", options, CancellationToken.None);

        var lines = await File.ReadAllLinesAsync(args, CancellationToken.None);
        Assert.Equal("/backups/oshpazim-nightly-2026-12-13.dump.age", lines[^2]);
        Assert.Equal("backup@100.64.0.7:", lines[^1]);
        Assert.Contains("StrictHostKeyChecking=yes", lines.Single(line => line.StartsWith("ssh ", StringComparison.Ordinal)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FailingMirror_NamesRsyncAndItsError()
    {
        var options = Options("pg_dump", "age");
        options.RsyncPath = Script("rsync", """echo 'ssh: connect to host 100.64.0.7 port 22: No route to host' >&2; exit 255""");
        options.Mirror.Target = "backup@100.64.0.7:";
        var error = await Assert.ThrowsAsync<BackupFailedException>(() => new ProcessBackupTools().MirrorAsync("/x", options, CancellationToken.None));
        Assert.Equal("rsync exited 255: ssh: connect to host 100.64.0.7 port 22: No route to host", error.Problem);
    }
}
