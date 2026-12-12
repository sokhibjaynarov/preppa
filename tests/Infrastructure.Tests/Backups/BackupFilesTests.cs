using Oshpazim.Infrastructure.Backups;

namespace Oshpazim.Infrastructure.Tests.Backups;

/// <summary>NightlyBackup's file names and the 7-day retention (SPEC "Background job'lar" → NightlyBackup).</summary>
public sealed class BackupFilesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 22, 30, 0, TimeSpan.Zero); // 03:30 on the 13th in Tashkent

    [Fact]
    public void Names_RoundTrip()
    {
        var nightly = BackupFiles.NightlyName(new DateOnly(2026, 12, 13));
        Assert.Equal("oshpazim-nightly-2026-12-13.dump.age", nightly);
        Assert.Equal(new BackupFile(nightly, BackupKind.Nightly, new DateTimeOffset(2026, 12, 13, 0, 0, 0, TimeSpan.FromHours(5))), BackupFiles.Parse(nightly));

        var preDeploy = BackupFiles.PreDeployName(Now, "96efeb6");
        Assert.Equal("oshpazim-predeploy-20261212T223000Z-96efeb6.dump.age", preDeploy);
        Assert.Equal(new BackupFile(preDeploy, BackupKind.PreDeploy, Now), BackupFiles.Parse(preDeploy));
    }

    [Theory]
    [InlineData("oshpazim-nightly-2026-12-13.dump.age.tmp")]
    [InlineData("notes.txt")]
    [InlineData("oshpazim-nightly-2026-13-40.dump.age")]
    [InlineData("oshpazim-predeploy-20261212T223000Z-UPPER.dump.age")]
    public void Strangers_AreNotBackups(string name) => Assert.Null(BackupFiles.Parse(name));

    [Theory]
    [InlineData("")]
    [InlineData("../etc")]
    [InlineData("a b")]
    [InlineData("0123456789012345678901234567890123456789x")]
    public void BadLabels_AreRefused(string label) => Assert.Throws<ArgumentException>(() => BackupFiles.PreDeployName(Now, label));

    [Fact]
    public void Retention_DeletesOlderThanSevenDays_ButNeverTheNewest()
    {
        var files = Enumerable.Range(0, 10)
            .Select(daysAgo => BackupFiles.Parse(BackupFiles.NightlyName(new DateOnly(2026, 12, 13).AddDays(-daysAgo)))!)
            .Append(BackupFiles.Parse(BackupFiles.PreDeployName(Now.AddDays(-8), "old"))!)
            .Append(BackupFiles.Parse(BackupFiles.PreDeployName(Now.AddDays(-1), "new"))!)
            .ToList();

        var deleted = BackupRetention.ToDelete(files, Now, 7).Select(file => file.Name).ToList();

        // 13th 03:30 Tashkent minus 7 days: older than the 6th 03:30. A nightly file stands for the start of its Tashkent
        // date, so the 6th goes too: 7 nightly files stay (the 7th to the 13th), oldest deleted first.
        Assert.Equal(
            ["oshpazim-nightly-2026-12-04.dump.age", "oshpazim-nightly-2026-12-05.dump.age", "oshpazim-predeploy-20261204T223000Z-old.dump.age", "oshpazim-nightly-2026-12-06.dump.age"],
            deleted);
    }

    [Fact]
    public void Retention_KeepsTheOnlyBackup_HoweverOld()
    {
        var old = BackupFiles.Parse(BackupFiles.NightlyName(new DateOnly(2026, 1, 1)))!;
        Assert.Empty(BackupRetention.ToDelete([old], Now, 7));
    }

    [Theory]
    [InlineData("age1ql3z7hjy54pw3hyww5ayyfg7zqgvc7w3j2elw8zmrj2kg5sfn9aqmcac8p", true)]
    [InlineData("AGE-SECRET-KEY-1QQQ", false)]
    [InlineData("age1short", false)]
    [InlineData("ssh-ed25519 AAAA", false)]
    public void AgeRecipient_IsAPublicKeyOnly(string value, bool valid) => Assert.Equal(valid, BackupOptions.IsAgeRecipient(value));
}
