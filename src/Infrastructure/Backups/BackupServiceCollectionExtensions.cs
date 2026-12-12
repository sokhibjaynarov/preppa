using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Oshpazim.Infrastructure.Backups;

public static class BackupServiceCollectionExtensions
{
    public static IServiceCollection AddOshpazimBackups(this IServiceCollection services)
    {
        services.AddOptions<BackupOptions>()
            .BindConfiguration(BackupOptions.SectionName)
            .Validate(options => !options.IsConfigured || BackupOptions.IsAgeRecipient(options.AgeRecipient),
                "Backup:AgeRecipient must be empty or an age public key (age1…).")
            .Validate(options => options.RetentionDays is >= 1 and <= 90, "Backup:RetentionDays must be 1-90.");
        services.TryAddSingleton<IBackupTools, ProcessBackupTools>();
        services.AddSingleton<DatabaseBackups>();
        return services;
    }
}
