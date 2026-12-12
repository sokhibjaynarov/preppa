using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Oshpazim.Api.Monitoring;
using Oshpazim.Api.Tests.Deadlines;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Backups;

namespace Oshpazim.Api.Tests.Monitoring;

/// <summary>
/// SPEC "Qabul mezonlari" → "Production deploy": the server's RAM or disk above 80% alerts the owners at most every
/// 6 hours (<c>alert_throttles</c>), and so does a newest backup older than 26 hours. Only this class uses the
/// <c>resources:*</c> and <c>backup:stale</c> throttle keys.
/// </summary>
public sealed class ResourceCheckJobTests(ApiPostgresFixture fixture) : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly string _directory = Directory.CreateTempSubdirectory("oshpazim-resource-backups-").FullName;
    private readonly FakeResources _resources = new();
    private ApiFactory? _factory;

    private IServiceProvider Services => (_factory ??= new ApiFactory(
        fixture.ConnectionString,
        new Dictionary<string, string?>
        {
            ["Monitoring:Resources:Enabled"] = "true",
            ["Backup:Directory"] = _directory,
            ["Backup:AgeRecipient"] = "age1ql3z7hjy54pw3hyww5ayyfg7zqgvc7w3j2elw8zmrj2kg5sfn9aqmcac8p",
        },
        builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IServerResources>();
            services.AddSingleton<IServerResources>(_resources);
        }))).Services;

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

    [Theory]
    [InlineData("MemTotal:        2014000 kB\nMemFree:          100000 kB\nMemAvailable:     402800 kB\n", 80)]
    [InlineData("MemTotal:        2000000 kB\nMemAvailable:    2000000 kB\n", 0)]
    [InlineData("MemTotal:        2000000 kB\n", null)]
    public void MemInfo_UsedPercent(string memInfo, int? expected) => Assert.Equal(expected, MemInfo.UsedPercent(memInfo));

    [Fact]
    public async Task HighMemoryAndDisk_AlertOnceInSixHours_AtEightyPercentNot()
    {
        await FreshBackupAsync();
        var owner = await Seed.ApiSeed.SeedAdminAsync(Services, AdminRole.Owner);
        try
        {
            var job = Services.GetRequiredService<ResourceCheckJob>();
            _resources.Memory = 80;
            _resources.Disk = 80;
            Assert.Empty(await job.RunOnceAsync([owner.TelegramId], Ct)); // "80% dan oshsa": 80 is not above

            _resources.Memory = 91;
            _resources.Disk = 85;
            Assert.Equal(["resources:ram", "resources:disk"], await job.RunOnceAsync([owner.TelegramId], Ct));
            Assert.Empty(await job.RunOnceAsync([owner.TelegramId], Ct));

            var messages = await OwnerMessagesAsync(owner.TelegramId);
            Assert.Single(messages, text => text.Contains("RAM", StringComparison.Ordinal) && text.Contains("91%", StringComparison.Ordinal));
            Assert.Single(messages, text => text.Contains("85%", StringComparison.Ordinal) && text.Contains("80%", StringComparison.Ordinal) && !text.Contains("RAM", StringComparison.Ordinal));
        }
        finally
        {
            await RemoveAdminAsync(owner.UserId);
        }
    }

    [Fact]
    public async Task StaleBackup_AlertsTheOwners()
    {
        var file = Path.Combine(_directory, BackupFiles.NightlyName(new DateOnly(2026, 12, 1)));
        await File.WriteAllBytesAsync(file, [1], Ct);
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddHours(-30));
        var owner = await Seed.ApiSeed.SeedAdminAsync(Services, AdminRole.Owner);
        try
        {
            _resources.Memory = 10;
            _resources.Disk = 10;
            Assert.Equal(["backup:stale"], await Services.GetRequiredService<ResourceCheckJob>().RunOnceAsync([owner.TelegramId], Ct));
            Assert.Single(await OwnerMessagesAsync(owner.TelegramId), text => text.Contains("30", StringComparison.Ordinal));
        }
        finally
        {
            await RemoveAdminAsync(owner.UserId);
            File.Delete(file);
        }
    }

    [Fact]
    public async Task Disabled_ChecksNothing()
    {
        await using var factory = new ApiFactory(fixture.ConnectionString, configure: builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IServerResources>();
            services.AddSingleton<IServerResources>(new FakeResources { Memory = 99, Disk = 99 });
        }));
        await factory.Services.GetRequiredService<ResourceCheckJob>().RunAsync(Ct);
        Assert.Equal(0, await DeadlineWorld.WithDbAsync(factory.Services, db => db.Database
            .SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM alert_throttles WHERE key LIKE 'resources:%'").SingleAsync(Ct)));
    }

    private async Task FreshBackupAsync() =>
        await File.WriteAllBytesAsync(Path.Combine(_directory, BackupFiles.NightlyName(DateOnly.FromDateTime(DateTime.UtcNow))), [1], Ct);

    private Task<List<string>> OwnerMessagesAsync(long telegramId) =>
        DeadlineWorld.WithDbAsync(Services, async db => (await db.OutboxMessages.AsNoTracking()
                .Where(row => row.ChatId == telegramId && row.Method == "sendMessage").Select(row => row.Payload).ToListAsync(Ct))
            .Select(text => text ?? "").ToList());

    private Task ClearThrottlesAsync() =>
        DeadlineWorld.WithDbAsync(fixture.Services, db => db.Database.ExecuteSqlAsync(
            $"DELETE FROM alert_throttles WHERE key LIKE 'resources:%' OR key = 'backup:stale'", CancellationToken.None));

    private Task RemoveAdminAsync(long userId) =>
        DeadlineWorld.WithDbAsync(Services, db => db.AdminUsers.Where(row => row.UserId == userId).ExecuteDeleteAsync(CancellationToken.None));

    private sealed class FakeResources : IServerResources
    {
        public int? Memory { get; set; }

        public int? Disk { get; set; }

        public int? MemoryPercent() => Memory;

        public int? DiskPercent() => Disk;
    }
}
