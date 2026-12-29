using Microsoft.EntityFrameworkCore;
using Preppa.Api.Auth;
using Preppa.Api.Tests.Billing.Online;
using Preppa.Infrastructure.Images;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Receipts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Hosting;
using Preppa.Api.Telegram;
using Preppa.Api.Telegram.Outbox;
using Preppa.Api.Telegram.Platform;
using Preppa.Api.Telegram.Provisioning;
using Preppa.Infrastructure.Telegram.Bots;
using Preppa.Tests.Shared;

namespace Preppa.Api.Tests;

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
        typeof(Preppa.Api.Telegram.MenuPosts.MenuPostPublisher), typeof(Preppa.Api.Telegram.MenuPosts.MenuPostUpdater),
    ];

    public const string WebhookBaseUrl = "https://api.preppa.test";

    public const string MiniAppUrl = "https://app.preppa.test/";

    /// <summary>The fake Bot API every bot client of this host talks to.</summary>
    public FakeTelegramApi Telegram { get; } = new();

    /// <summary>Public origin of stored images; objects live in <see cref="Images"/>, never in R2.</summary>
    public const string ImageBaseUrl = "https://img.preppa.test";

    /// <summary>The image store of this host (in memory).</summary>
    public InMemoryImageStore Images { get; } = new();

    /// <summary>The private receipts bucket of this host (in memory; objects are the encrypted bytes).</summary>
    public InMemoryReceiptStore Receipts { get; } = new();

    /// <summary>The fake WLCM partner API this host talks to (step 19c): invoices paid through an app.</summary>
    public FakeWlcmApi Wlcm { get; } = new();

    /// <summary><c>Admin:PanelUrl</c>: owner-bot replies link cooks to it.</summary>
    public const string AdminPanelUrl = "https://admin.preppa.test";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Postgres", postgresConnectionString);
        builder.UseSetting("Telegram:TokenEncryptionKey", TestSettings.TelegramTokenEncryptionKey);
        builder.UseSetting("Telegram:PlatformBotToken", TestSettings.TelegramPlatformBotToken);
        builder.UseSetting("Telegram:InitDataPublicKey", TelegramSigner.InitDataPublicKey);
        builder.UseSetting("Telegram:WebhookBaseUrl", WebhookBaseUrl);
        builder.UseSetting("Telegram:MiniAppUrl", MiniAppUrl);
        builder.UseSetting("Auth:JwtSigningKey", TestSettings.JwtSigningKey);
        builder.UseSetting("Admin:PanelUrl", AdminPanelUrl);
        builder.UseSetting("R2:AccountId", "test-account");
        builder.UseSetting("R2:AccessKeyId", "test-key");
        builder.UseSetting("R2:SecretAccessKey", "test-secret");
        builder.UseSetting("R2:Bucket", "preppa-test");
        builder.UseSetting("R2:PublicBaseUrl", ImageBaseUrl);

        // Step 16: receipts in their own (in-memory) private bucket, encrypted with a test key.
        builder.UseSetting("Receipts:Bucket", "preppa-receipts-test");
        builder.UseSetting("Receipts:EncryptionKey", TestSettings.ReceiptsEncryptionKey);

        // No Hangfire: every host shares one database, and a job run would close or remind another test's menus.
        // Tests run the jobs themselves, for their own cook only (RunOnceAsync).
        builder.UseSetting("Jobs:Enabled", "false");

        // Step 12: the cook's reports refresh the stats view on every read here, so a test sees its own orders.
        builder.UseSetting("Reports:RefreshInterval", "00:00:00");

        // 21-qadam: a cook's site is <slug>.preppa.test; nothing is kept, so a test sees its own change (StoreCacheTests keeps).
        builder.UseSetting("Store:HostSuffix", ".preppa.test");
        builder.UseSetting("Store:CacheFor", "00:00:00");

        // Step 13: courier tests send many unknown tokens in parallel; CourierRateLimitTests sets small limits itself.
        builder.UseSetting("Courier:UnknownTokenPermitsPerMinute", "100000");

        // The test server's requests have no address, so all tests together are one visitor; AddressLimitTests sets
        // small limits itself.
        foreach (var limit in typeof(AddressLimitOptions).GetProperties().Where(property => property.CanWrite))
        {
            builder.UseSetting($"{AddressLimitOptions.SectionName}:{limit.Name}", "100000");
        }

        // All tests together are "everybody" for the limit of the reports from browsers; ClientErrorEndpointTests sets a small one.
        builder.UseSetting("ClientErrors:Burst", "100000");

        // Step 19c: invoices can be paid through an app; every WLCM call goes to Wlcm (in memory). The webhook is not
        // registered on start (WlcmWebhookBootstrapperTests runs it); the prefix keeps test orders apart from others.
        builder.UseSetting("Wlcm:ApiKey", "test-key");
        builder.UseSetting("Wlcm:ApiSecret", "test-secret");
        builder.UseSetting("Wlcm:WebhookSecret", TestSettings.WlcmWebhookSecret);
        builder.UseSetting("Wlcm:Providers", "click,payme");
        builder.UseSetting("Wlcm:OrderPrefix", "test");
        builder.UseSetting("Wlcm:RegisterWebhook", "false");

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
            services.RemoveAll<IImageStore>();
            services.AddSingleton<IImageStore>(Images);
            services.RemoveAll<IReceiptStore>();
            services.AddSingleton<IReceiptStore>(Receipts);
            services.ConfigureDbContext<PreppaDbContext>(options => options.AddInterceptors(NamedAuditActions.Instance));

            // "Wlcm" is the package's (internal) client name; its signing handler stays above this primary handler.
            services.AddHttpClient("Wlcm").ConfigurePrimaryHttpMessageHandler(() => Wlcm);

            // Telegram's pace (25 a second per bot, one a second per private chat) is the gateway's (BotGatewayTests). Here every test owner
            // gets every test's owner alert through one shared outbox, 16 chats at a time: at the real pace the owner
            // chats and the platform bot fall behind the 20-second outbox waits as tests add owners.
            services.RemoveAll<BotRateLimits>();
            services.AddSingleton(new BotRateLimits { PerBotPerSecond = 500, PerPrivateChatPerSecond = 50, PrivateChatBurst = 50 });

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
