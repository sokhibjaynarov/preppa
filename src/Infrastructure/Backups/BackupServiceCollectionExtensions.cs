using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Preppa.Infrastructure.Images;

namespace Preppa.Infrastructure.Backups;

public static class BackupServiceCollectionExtensions
{
    public static IServiceCollection AddPreppaBackups(this IServiceCollection services)
    {
        services.AddOptions<BackupOptions>()
            .BindConfiguration(BackupOptions.SectionName)
            .Validate(options => !options.IsConfigured || BackupOptions.IsAgeRecipient(options.AgeRecipient),
                "Backup:AgeRecipient must be empty or an age public key (age1…).")
            .Validate(options => options.RetentionDays is >= 1 and <= 90, "Backup:RetentionDays must be 1-90.")
            .Validate<IOptions<R2Options>>(
                (options, r2) => !options.Offsite.IsEnabled || r2.Value.IsConfigured,
                "Backup:Offsite:Bucket (R2_BACKUP_BUCKET) needs R2 (R2_ACCOUNT_ID, R2_ACCESS_KEY_ID, R2_SECRET_ACCESS_KEY) to be configured.")
            .Validate<IOptions<R2Options>>(
                (options, r2) => !options.Offsite.IsEnabled
                    || !string.Equals(options.Offsite.Bucket.Trim(), r2.Value.Bucket.Trim(), StringComparison.OrdinalIgnoreCase),
                "Backup:Offsite:Bucket must be a private bucket of its own, not the public photos bucket (R2_BUCKET).")
            .ValidateOnStart();
        services.TryAddSingleton<IBackupTools, ProcessBackupTools>();
        services.TryAddSingleton<IBackupOffsiteStore>(provider =>
        {
            var backup = provider.GetRequiredService<IOptions<BackupOptions>>();
            return backup.Value.Offsite.IsEnabled
                ? new R2BackupStore(provider.GetRequiredService<IOptions<R2Options>>(), backup)
                : new NoBackupOffsiteStore();
        });
        services.AddSingleton<DatabaseBackups>();
        return services;
    }
}
