using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Oshpazim.Api.Backups;
using Oshpazim.Api.Tests.Deadlines;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Backups;

namespace Oshpazim.Api.Tests.Backups;

/// <summary>
/// NightlyBackup (SPEC "Background job'lar"): a backup lands in the directory; a failure alerts the owners once per
/// date and fails the run; a failed copy to the second location alerts at most every 6 hours; with no age recipient
/// (local, test stacks) the job does nothing. Only this class uses the <c>backup:*</c> throttle keys.
/// </summary>
public sealed class NightlyBackupJobTests(ApiPostgresFixture fixture) : IAsyncLifetime
{
    private const string Recipient = "age1ql3z7hjy54pw3hyww5ayyfg7zqgvc7w3j2elw8zmrj2kg5sfn9aqmcac8p";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly string _directory = Directory.CreateTempSubdirectory("oshpazim-job-backups-").FullName;
    private readonly FakeTools _tools = new();
    private ApiFactory? _factory;

    private ApiFactory Factory(bool configured = true, string mirror = "") => _factory ??= new ApiFactory(
        fixture.ConnectionString,
        new Dictionary<string, string?>
        {
            ["Backup:Directory"] = _directory,
            ["Backup:AgeRecipient"] = configured ? Recipient : "",
            ["Backup:Mirror:Target"] = mirror,
        },
        builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IBackupTools>();
            services.AddSingleton<IBackupTools>(_tools);
        }));

    public ValueTask InitializeAsync() => new(ClearThrottlesAsync());

    public async ValueTask DisposeAsync()
    {
        await ClearThrottlesAsync();
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public async Task Backup_LandsInTheDirectory()
    {
        var job = Factory().Services.GetRequiredService<NightlyBackupJob>();
        Assert.Null(await job.RunOnceAsync([], Ct));
        Assert.Single(Directory.GetFiles(_directory, "oshpazim-nightly-*.dump.age"));
    }

    [Fact]
    public async Task WithoutARecipient_NothingRuns()
    {
        var job = Factory(configured: false).Services.GetRequiredService<NightlyBackupJob>();
        Assert.Null(await job.RunOnceAsync([], Ct));
        Assert.Equal(0, _tools.Dumps);
    }

    [Fact]
    public async Task FailedBackup_AlertsTheOwnersOncePerDate_AndFailsTheRun()
    {
        var services = Factory().Services;
        var owner = await Seed.ApiSeed.SeedAdminAsync(services, AdminRole.Owner);
        try
        {
            _tools.FailDump = true;
            var job = services.GetRequiredService<NightlyBackupJob>();
            Assert.Equal("pg_dump exited 1: connection refused", await job.RunOnceAsync([owner.TelegramId], Ct));
            Assert.Equal("pg_dump exited 1: connection refused", await job.RunOnceAsync([owner.TelegramId], Ct));

            var alert = Assert.Single(await OwnerMessagesAsync(services, owner.TelegramId, "pg_dump"));
            Assert.Contains("nightly-backup", alert, StringComparison.Ordinal);

            var error = await Assert.ThrowsAsync<BackupFailedException>(() => job.RunAsync(Ct));
            Assert.Contains("connection refused", error.Message, StringComparison.Ordinal);
            Assert.Empty(Directory.GetFiles(_directory));
        }
        finally
        {
            await RemoveAdminAsync(services, owner.UserId);
        }
    }

    [Fact]
    public async Task FailedCopy_KeepsTheLocalBackup_AndAlertsAtMostEverySixHours()
    {
        var services = Factory(mirror: "backup@100.64.0.7:").Services;
        var owner = await Seed.ApiSeed.SeedAdminAsync(services, AdminRole.Owner);
        try
        {
            _tools.FailMirror = true;
            var job = services.GetRequiredService<NightlyBackupJob>();
            Assert.Equal("mirror: rsync exited 255: no route to host", await job.RunOnceAsync([owner.TelegramId], Ct));
            Assert.NotNull(await job.RunOnceAsync([owner.TelegramId], Ct));

            Assert.Single(Directory.GetFiles(_directory, "*.dump.age"));
            var alert = Assert.Single(await OwnerMessagesAsync(services, owner.TelegramId, "rsync"));
            Assert.Contains("Tailscale", alert, StringComparison.Ordinal);
        }
        finally
        {
            await RemoveAdminAsync(services, owner.UserId);
        }
    }

    private static Task<List<string>> OwnerMessagesAsync(IServiceProvider services, long telegramId, string marker) =>
        DeadlineWorld.WithDbAsync(services, async db => (await db.OutboxMessages.AsNoTracking()
                .Where(row => row.ChatId == telegramId && row.Method == "sendMessage").Select(row => row.Payload).ToListAsync(Ct))
            .Select(text => text ?? "").Where(text => text.Contains(marker, StringComparison.Ordinal)).ToList());

    private Task ClearThrottlesAsync() =>
        DeadlineWorld.WithDbAsync(fixture.Services, db => db.Database.ExecuteSqlAsync(
            $"DELETE FROM alert_throttles WHERE key LIKE 'backup:%'", CancellationToken.None));

    private static Task RemoveAdminAsync(IServiceProvider services, long userId) =>
        DeadlineWorld.WithDbAsync(services, db => db.AdminUsers.Where(row => row.UserId == userId).ExecuteDeleteAsync(CancellationToken.None));

    private sealed class FakeTools : IBackupTools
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
}
