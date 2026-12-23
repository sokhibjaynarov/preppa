using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Preppa.Api.Cli;
using Preppa.Infrastructure.Backups;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Api.Tests.Backups;

/// <summary>
/// The deploy's <c>backup</c> command (<c>update.sh</c> stops when it exits non-zero): the encrypted dump is written
/// locally and, with an off-site bucket, uploaded to R2 (owner 2026-12-16). A failed upload only warns: the local copy
/// is there, so an R2 outage does not block a deploy.
/// </summary>
public sealed class BackupCommandTests : IDisposable
{
    private const string Recipient = "age1ql3z7hjy54pw3hyww5ayyfg7zqgvc7w3j2elw8zmrj2kg5sfn9aqmcac8p";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly string _directory = Directory.CreateTempSubdirectory("preppa-cli-backups-").FullName;
    private readonly FakeBackupOffsite _offsite = new();

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public async Task Backup_IsWrittenAndUploaded()
    {
        using var services = Services(offsiteBucket: "preppa-backups");

        Assert.Equal(0, await BackupCommand.RunAsync(services, ["--label", "abc1234"], Ct));

        var local = Assert.Single(Directory.GetFiles(_directory, "preppa-predeploy-*-abc1234.dump.age"));
        Assert.Equal(local, Assert.Single(_offsite.Uploaded));
    }

    [Fact]
    public async Task FailedUpload_KeepsTheLocalBackup_AndTheDeployGoesOn()
    {
        _offsite.Fail = true;
        using var services = Services(offsiteBucket: "preppa-backups");

        Assert.Equal(0, await BackupCommand.RunAsync(services, ["--label", "abc1234"], Ct));

        Assert.Single(Directory.GetFiles(_directory, "preppa-predeploy-*-abc1234.dump.age"));
        Assert.Equal(1, _offsite.Attempts);
    }

    /// <summary>
    /// The store itself tries for half an hour in all; the "Deploy production" job is cancelled after 20 minutes, with the
    /// deploy still waiting and no word of why.
    /// </summary>
    [Fact]
    public async Task AnUploadThatDoesNotEnd_HoldsTheDeployForMinutesOnly()
    {
        _offsite.Silent = true;
        using var services = Services(offsiteBucket: "preppa-backups");

        var deploy = BackupCommand.RunAsync(services, ["--label", "abc1234"], TimeSpan.FromMilliseconds(200), Ct);

        Assert.Equal(0, await deploy.WaitAsync(TimeSpan.FromSeconds(20), Ct));
        Assert.Single(Directory.GetFiles(_directory, "preppa-predeploy-*-abc1234.dump.age"));
        Assert.Equal(1, _offsite.Attempts);
        Assert.Empty(_offsite.Uploaded);
        Assert.InRange(BackupCommand.UploadLimit, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5));
    }

    [Fact]
    public async Task WithoutAnOffsiteBucket_NothingIsUploaded()
    {
        using var services = Services(offsiteBucket: "");

        Assert.Equal(0, await BackupCommand.RunAsync(services, [], Ct));

        Assert.Single(Directory.GetFiles(_directory, "preppa-predeploy-*-manual.dump.age"));
        Assert.Equal(0, _offsite.Attempts);
    }

    private ServiceProvider Services(string offsiteBucket)
    {
        var services = new ServiceCollection().AddLogging();
        services.AddSingleton(Options.Create(new BackupOptions
        {
            Directory = _directory,
            AgeRecipient = Recipient,
            Offsite = { Bucket = offsiteBucket },
        }));
        services.AddSingleton(Options.Create(new ConnectionStringOptions { Postgres = "Host=db;Database=d;Username=u;Password=p" }));
        services.AddSingleton<IBackupTools>(new FakeBackupTools());
        services.AddSingleton<IBackupOffsiteStore>(_offsite);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<DatabaseBackups>();
        return services.BuildServiceProvider();
    }
}
