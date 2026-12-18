using Microsoft.Extensions.Options;
using Wlcm.AspNetCore;

namespace Preppa.Api.Billing.Online;

/// <summary>
/// <c>POST /wlcm/webhook</c> (step 19c): WLCM's payment events, signed with <c>Wlcm:WebhookSecret</c>. Mapped only when
/// apps are on; the package makes it anonymous and checks the signature (401 for a bad one).
/// </summary>
public static class WlcmWebhookEndpoints
{
    public const string Path = OnlineBilling.WlcmWebhookPath;

    public static IEndpointRouteBuilder MapWlcmWebhookEndpoint(this IEndpointRouteBuilder endpoints)
    {
        if (endpoints.ServiceProvider.GetRequiredService<OnlineBilling>().IsEnabled)
        {
            endpoints.MapWlcmWebhook<WlcmPaymentHandler>(
                Path, services => services.GetRequiredService<IOptions<WlcmBillingOptions>>().Value.WebhookSecret);
        }

        return endpoints;
    }
}
