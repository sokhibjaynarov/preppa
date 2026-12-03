using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Hosting;
using Oshpazim.Api.Telegram;
using Oshpazim.Api.Telegram.Outbox;
using Oshpazim.Api.Telegram.Platform;
using Oshpazim.Api.Telegram.Provisioning;
using Oshpazim.Infrastructure.Telegram.Bots;
using Oshpazim.Tests.Shared;

namespace Oshpazim.Api.Tests;

/// <summary>
/// Test host with the settings startup validation requires. <paramref name="overrides"/> are applied last,
/// so a test can replace any of them (or add others). Bot API calls go to <see cref="Telegram"/>, never to Telegram.
/// </summary>
/// <param name="botWorkers">
/// Run the bots' background services (provisioning, platform bot setup, update retention). Only the shared host
/// does: every host sees the shared database, and a second host's worker would set up another test's bot through
/// its own fake Bot API.
/// </param>
public sealed class ApiFactory(
    string postgresConnectionString,
    IReadOnlyDictionary<string, string?>? overrides = null,
    Action<IWebHostBuilder>? configure = null,
    bool botWorkers = false) : WebApplicationFactory<Program>
{
    private static readonly Type[] BotWorkerTypes =
    [
        typeof(BotProvisioningWorker), typeof(PlatformBotBootstrapper), typeof(ReceivedUpdateRetention), typeof(OutboxSender),
    ];

    public const string WebhookBaseUrl = "https://api.oshpazim.test";

    public const string MiniAppUrl = "https://app.oshpazim.test/";

    /// <summary>The fake Bot API every bot client of this host talks to.</summary>
    public FakeTelegramApi Telegram { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Postgres", postgresConnectionString);
        builder.UseSetting("Telegram:TokenEncryptionKey", TestSettings.TelegramTokenEncryptionKey);
        builder.UseSetting("Telegram:PlatformBotToken", TestSettings.TelegramPlatformBotToken);
        builder.UseSetting("Telegram:WebhookBaseUrl", WebhookBaseUrl);
        builder.UseSetting("Telegram:MiniAppUrl", MiniAppUrl);
        builder.UseSetting("Auth:JwtSigningKey", TestSettings.JwtSigningKey);

        foreach (var (key, value) in overrides ?? new Dictionary<string, string?>())
        {
            builder.UseSetting(key, value);
        }

        // No console or Windows EventLog output: background services log errors while a test host shuts down,
        // and the EventLog provider throws ObjectDisposedException into requests then. Tests add their own providers.
        builder.ConfigureLogging(logging => logging.ClearProviders());

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<TelegramHttp>();
            services.AddSingleton(new TelegramHttp(Telegram));

            if (!botWorkers)
            {
                foreach (var worker in services.Where(descriptor => descriptor.ServiceType == typeof(IHostedService)
                    && BotWorkerTypes.Contains(descriptor.ImplementationType)).ToList())
                {
                    services.Remove(worker);
                }
            }
        });

        configure?.Invoke(builder);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            Telegram.Dispose();
        }
    }
}
