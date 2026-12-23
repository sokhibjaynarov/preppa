using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Preppa.Infrastructure.Images;
using Preppa.Infrastructure.Receipts;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Telegram;
using Preppa.Infrastructure.Telegram.Bots;

namespace Preppa.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Health checks with this tag must pass before the app can serve traffic.</summary>
    public const string ReadinessTag = "ready";

    private static readonly TimeSpan PostgresHealthCheckTimeout = TimeSpan.FromSeconds(5);

    public static IServiceCollection AddInfrastructure(this IServiceCollection services)
    {
        services.AddOptions<ConnectionStringOptions>()
            .BindConfiguration(ConnectionStringOptions.SectionName)
            .Validate(
                options => !string.IsNullOrWhiteSpace(options.Postgres),
                "ConnectionStrings:Postgres is required.")
            .ValidateOnStart();

        services.AddOptions<DatabaseOptions>()
            .BindConfiguration(DatabaseOptions.SectionName);

        // Messages name the setting only; values are secrets and are never included.
        services.AddOptions<TelegramOptions>()
            .BindConfiguration(TelegramOptions.SectionName)
            .Validate(
                options => TelegramOptionsValidator.TryDecodeKey(options.TokenEncryptionKey) is not null,
                "Telegram:TokenEncryptionKey must be base64 of exactly 32 bytes.")
            .Validate(
                options => TelegramOptionsValidator.IsValidPlatformBotToken(options.PlatformBotToken),
                "Telegram:PlatformBotToken must look like <digits>:<letters, digits, '_' or '-'>.")
            .Validate(
                options => TelegramOptionsValidator.IsEd25519PublicKey(options.InitDataPublicKey),
                "Telegram:InitDataPublicKey must be the hex of a 32-byte Ed25519 public key.")
            .Validate(
                options => TelegramOptionsValidator.IsEmptyOrHttpsUrl(options.WebhookBaseUrl),
                "Telegram:WebhookBaseUrl must be empty or an https URL without query or fragment.")
            .Validate(
                options => TelegramOptionsValidator.IsEmptyOrHttpsUrl(options.MiniAppUrl),
                "Telegram:MiniAppUrl must be empty or an https URL without query or fragment.")
            .Validate(
                options => TelegramOptionsValidator.IsEmptyOrPrivacyPage(options.PrivacyUrl),
                "Telegram:PrivacyUrl must be empty or the landing's page, https://<landing>/privacy/.")
            .ValidateOnStart();

        // Images (R2). All settings empty: not configured, uploads fail with ImageStoreUnavailableException.
        services.AddOptions<R2Options>()
            .BindConfiguration(R2Options.SectionName)
            .Validate(
                options => !options.IsConfigured || options.IsComplete,
                "R2: AccountId, AccessKeyId, SecretAccessKey, Bucket and PublicBaseUrl must all be set, or all be empty.")
            .Validate(
                options => !options.IsConfigured || R2Options.IsPlainHttpsUrl(options.PublicBaseUrl),
                "R2:PublicBaseUrl must be an https URL without query or fragment.")
            .ValidateOnStart();
        services.TryAddSingleton<IImageStore>(serviceProvider =>
        {
            var options = serviceProvider.GetRequiredService<IOptions<R2Options>>();
            return options.Value.IsConfigured ? new R2ImageStore(options, serviceProvider.GetService<ILogger<R2ImageStore>>()) : new UnconfiguredImageStore();
        });
        services.AddSingleton<ImageUrls>();
        services.AddSingleton(new ImageGate());
        services.AddSingleton<ImageUploads>();

        // Step 16: card payment receipts, encrypted, in a private R2 bucket of their own.
        services.AddReceipts();

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IBotTokenProtector, BotTokenProtector>();

        // Bot API calls: one HttpClient (not IHttpClientFactory, whose logs would carry token URLs),
        // one client per bot, one send queue per bot.
        services.TryAddSingleton<TelegramHttp>();
        services.TryAddSingleton(new BotRateLimits());
        services.AddSingleton<BotClients>();
        services.AddSingleton<IBotErrorRecorder, BotErrorRecorder>();
        services.AddSingleton<BotGateway>();
        services.AddSingleton<PlatformBot>();
        services.AddScoped<Users.TelegramUserStore>();
        services.AddScoped<Orders.OrderPlacement>();
        services.AddScoped<Orders.OrderChanges>();
        services.AddScoped<Orders.OrderCancellation>();
        services.AddScoped<Orders.OrderHandOver>();
        services.AddScoped<Orders.OrderPayments>();
        services.AddScoped<Orders.PaymentReceipts>();
        services.AddScoped<ReceiptRetention>();
        services.AddScoped<Orders.CustomerPayments>();
        services.AddScoped<Menus.MenuCloser>();
        services.AddScoped<Courier.CourierLinks>();
        services.AddScoped<Courier.CourierPaymentConfirmations>();
        services.AddScoped<Courier.CourierReconciliation>();

        // Singleton on purpose: every merge opens its own scope, so its context never inherits a request's tenant.
        services.AddSingleton<Users.CustomerProfileMerger>();
        services.AddSingleton<Users.CustomerEraser>();

        services.AddSingleton(serviceProvider =>
        {
            var options = serviceProvider.GetRequiredService<IOptions<ConnectionStringOptions>>().Value;
            return NpgsqlDataSource.Create(options.Postgres);
        });

        // One tenant per scope (request or job unit); the DbContext filters by it.
        services.AddScoped<CookTenant>();
        services.AddScoped<ICookTenant>(serviceProvider => serviceProvider.GetRequiredService<CookTenant>());

        services.AddDbContext<PreppaDbContext>((serviceProvider, options) => options
            .UseNpgsql(serviceProvider.GetRequiredService<NpgsqlDataSource>())
            .UseSnakeCaseNamingConvention());

        services.AddHealthChecks()
            .AddCheck<PostgresHealthCheck>(
                "postgres",
                failureStatus: null,
                tags: [ReadinessTag],
                timeout: PostgresHealthCheckTimeout);

        return services;
    }
}
