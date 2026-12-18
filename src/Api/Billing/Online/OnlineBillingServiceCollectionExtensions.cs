using Microsoft.Extensions.Options;
using Wlcm;

namespace Preppa.Api.Billing.Online;

public static class OnlineBillingServiceCollectionExtensions
{
    /// <summary>
    /// Step 19c. The WLCM client is registered only with an API key, so a host without keys has no <see cref="IWlcmClient"/>
    /// and makes no WLCM call. No hedging handler: the package sends a write once (its README).
    /// </summary>
    public static IServiceCollection AddOnlineBilling(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(WlcmBillingOptions.SectionName);
        services.AddOptions<WlcmBillingOptions>().Bind(section).ValidateOnStart();
        services.AddSingleton<IValidateOptions<WlcmBillingOptions>, WlcmBillingOptionsValidator>();
        services.AddSingleton<OnlineBilling>();
        services.AddSingleton<InvoicePayRefs>();
        services.AddSingleton<InvoicePayLinks>();
        services.AddScoped<OnlinePaymentAlerts>();
        services.AddScoped<OnlinePayments>();
        services.AddScoped<InvoicePaymentOrders>();
        services.AddScoped<WlcmPaymentHandler>();
        services.AddSingleton<WlcmWebhookBootstrapper>();
        services.AddHostedService(provider => provider.GetRequiredService<WlcmWebhookBootstrapper>());

        if (!string.IsNullOrWhiteSpace(section[nameof(WlcmBillingOptions.ApiKey)]))
        {
            services.AddWlcm(section);
        }

        return services;
    }
}
