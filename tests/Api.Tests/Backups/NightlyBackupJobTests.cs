using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Preppa.Api.Backups;
using Preppa.Api.Tests.Deadlines;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Backups;

namespace Preppa.Api.Tests.Backups;

/// <summary>
/// NightlyBackup (SPEC "Background job'lar"): a backup lands in the directory; a failure alerts the owners once per
/// date and fails the run; a failed copy to the second location or to R2 (owner 2026-12-16) alerts at most every 6 hours
/// and keeps the local backup; with no age recipient (local, test stacks) the job does nothing. Only this class uses the
/// <c>backup:*</c> throttle keys.
/// </summary>
public sealed class NightlyBackupJobTests(ApiPostgresFixture fixture) : IAsyncLifetime
{
    private const string Recipient = "age1ql3z7hjy54pw3hyww5ayyfg7zqgvc7w3j2elw8zmrj2kg5sfn9aqmcac8p";

    /// <summary>Not <c>ApiFactory</c>'s photos bucket (<c>preppa-test</c>): the backups bucket is private and its own.</summary>
    private const string OffsiteBucket = "preppa-backups-test";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly string _directory = Directory.CreateTempSubdirectory("preppa-job-backups-").FullName;
    private readonly FakeBackupTools _tools = new();
    private readonly FakeBackupOffsite _offsite = new();
    private ApiFactory? _factory;

    private ApiFactory Factory(bool configured = true, string mirror = "", string offsite = "") => _factory ??= new ApiFactory(
        fixture.ConnectionString,
        new Dictionary<string, string?>
        {
            ["Backup:Directory"] = _directory,
            ["Backup:AgeRecipient"] = configured ? Recipient : "",
            ["Backup:Mirror:Target"] = mirror,
            ["Backup:Offsite:Bucket"] = offsite,
        },
        builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IBackupTools>();
            services.AddSingleton<IBackupTools>(_tools);
            services.RemoveAll<IBackupOffsiteStore>();
            services.AddSingleton<IBackupOffsiteStore>(_offsite);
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
        Assert.Single(Directory.GetFiles(_directory, "preppa-nightly-*.dump.age"));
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

    [Fact]
    public async Task WithAnOffsiteBucket_TheBackupIsUploaded()
    {
        var job = Factory(offsite: OffsiteBucket).Services.GetRequiredService<NightlyBackupJob>();
        Assert.Null(await job.RunOnceAsync([], Ct));

        var local = Assert.Single(Directory.GetFiles(_directory, "preppa-nightly-*.dump.age"));
        Assert.Equal(local, Assert.Single(_offsite.Uploaded));
    }

    [Fact]
    public async Task WithoutAnOffsiteBucket_NothingIsUploaded()
    {
        var job = Factory().Services.GetRequiredService<NightlyBackupJob>();
        Assert.Null(await job.RunOnceAsync([], Ct));
        Assert.Equal(0, _offsite.Attempts);
    }

    [Fact]
    public async Task FailedUpload_KeepsTheLocalBackup_AlertsAtMostEverySixHours_AndFailsTheRun()
    {
        var services = Factory(offsite: OffsiteBucket).Services;
        var owner = await Seed.ApiSeed.SeedAdminAsync(services, AdminRole.Owner);
        try
        {
            _offsite.Fail = true;
            var job = services.GetRequiredService<NightlyBackupJob>();
            Assert.Equal("r2: " + FakeBackupOffsite.Forbidden, await job.RunOnceAsync([owner.TelegramId], Ct));
            Assert.NotNull(await job.RunOnceAsync([owner.TelegramId], Ct));

            Assert.Single(Directory.GetFiles(_directory, "*.dump.age"));
            var alert = Assert.Single(await OwnerMessagesAsync(services, owner.TelegramId, "AccessDenied"));
            Assert.Contains("R2", alert, StringComparison.Ordinal);
            await Assert.ThrowsAsync<BackupFailedException>(() => job.RunAsync(Ct));
        }
        finally
        {
            await RemoveAdminAsync(services, owner.UserId);
        }
    }

    [Fact]
    public async Task FailedCopyToTheSecondLocation_StillUploads()
    {
        var job = Factory(mirror: "backup@100.64.0.7:", offsite: OffsiteBucket).Services.GetRequiredService<NightlyBackupJob>();
        _tools.FailMirror = true;

        Assert.Equal("mirror: rsync exited 255: no route to host", await job.RunOnceAsync([], Ct));
        Assert.Single(_offsite.Uploaded);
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
}
