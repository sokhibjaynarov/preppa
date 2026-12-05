using Oshpazim.Api.Admin;
using Oshpazim.Api.Cooks;

namespace Oshpazim.Api.Owner;

public static class OwnerServices
{
    /// <summary>The admin panel's stats, the owner bot, the step 8 jobs and the cook activity tracker.</summary>
    public static IServiceCollection AddOwnerAndAdmin(this IServiceCollection services)
    {
        services.AddOptions<AdminPanelOptions>().BindConfiguration(AdminPanelOptions.SectionName);
        services.AddScoped<PlatformStats>();
        services.AddScoped<Broadcasts>();
        services.AddSingleton<BroadcastRecipientScope>();
        services.AddScoped<OwnerBot>();
        services.AddSingleton<CookActivityTracker>();
        services.AddSingleton<NightlyOwnerReportJob>();
        services.AddSingleton<WebhookHealthCheckJob>();
        services.AddScoped<RefreshStatsViewJob>();
        return services;
    }
}
