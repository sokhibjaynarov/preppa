using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;

namespace Preppa.Api.Tests.Billing.Online;

/// <summary>
/// A host as production runs until WLCM's real keys are in: the Production environment with sandbox keys. Payment apps
/// then serve only the cooks of <c>Wlcm:SandboxCookIds</c>.
/// </summary>
internal static class SandboxHost
{
    public static ApiFactory Create(string connectionString, string sandboxCookIds, ILoggerProvider? logs = null) => new(
        connectionString,
        new Dictionary<string, string?> { ["Wlcm:Environment"] = "Sandbox", ["Wlcm:SandboxCookIds"] = sandboxCookIds },
        builder =>
        {
            builder.UseEnvironment("Production");
            if (logs is not null)
            {
                builder.ConfigureLogging(logging => logging.AddProvider(logs));
            }
        });
}
