using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Preppa.Infrastructure.Backups;
using Preppa.Infrastructure.Images;

namespace Preppa.Infrastructure.Tests.Backups;

/// <summary>
/// <c>Backup:Offsite:Bucket</c> (compose <c>R2_BACKUP_BUCKET</c>) turns the off-site copy on. It needs the R2
/// credentials and a private bucket of its own: never the public photos bucket. A wrong setting stops the API at
/// start (and the deploy's <c>backup</c> command), not silently at 03:30.
/// </summary>
public sealed class BackupOffsiteOptionsTests
{
    private const string Recipient = "age1ql3z7hjy54pw3hyww5ayyfg7zqgvc7w3j2elw8zmrj2kg5sfn9aqmcac8p";

    [Fact]
    public void WithoutABucket_TheOffsiteCopyIsOff()
    {
        var options = Resolve(new() { ["Backup:AgeRecipient"] = Recipient });
        Assert.False(options.Offsite.IsEnabled);
    }

    [Fact]
    public void ABucketWithR2_IsOn()
    {
        var options = Resolve(WithR2(new() { ["Backup:AgeRecipient"] = Recipient, ["Backup:Offsite:Bucket"] = "preppa-backups" }));
        Assert.True(options.Offsite.IsEnabled);
        Assert.Equal("preppa-backups", options.Offsite.Bucket);
    }

    [Fact]
    public void ABucketWithoutR2_IsRefused()
    {
        var error = Assert.Throws<OptionsValidationException>(() =>
            Resolve(new() { ["Backup:AgeRecipient"] = Recipient, ["Backup:Offsite:Bucket"] = "preppa-backups" }));
        Assert.Contains("R2", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ThePublicPhotosBucket_IsRefused()
    {
        var error = Assert.Throws<OptionsValidationException>(() =>
            Resolve(WithR2(new() { ["Backup:AgeRecipient"] = Recipient, ["Backup:Offsite:Bucket"] = "preppa" })));
        Assert.Contains("private bucket of its own", error.Message, StringComparison.Ordinal);
    }

    private static Dictionary<string, string?> WithR2(Dictionary<string, string?> values)
    {
        values["R2:AccountId"] = "account";
        values["R2:AccessKeyId"] = "key";
        values["R2:SecretAccessKey"] = "secret";
        values["R2:Bucket"] = "preppa";
        values["R2:PublicBaseUrl"] = "https://img.preppa.test";
        return values;
    }

    private static BackupOptions Resolve(Dictionary<string, string?> values)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var services = new ServiceCollection().AddSingleton<IConfiguration>(configuration);
        services.AddOptions<R2Options>().BindConfiguration(R2Options.SectionName);
        services.AddPreppaBackups();
        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptions<BackupOptions>>().Value;
    }
}
