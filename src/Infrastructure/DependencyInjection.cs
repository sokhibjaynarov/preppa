using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Npgsql;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using Oshpazim.Infrastructure.Telegram;

namespace Oshpazim.Infrastructure;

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
            .ValidateOnStart();

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IBotTokenProtector, BotTokenProtector>();
        services.AddScoped<Users.TelegramUserStore>();

        // Singleton on purpose: every merge opens its own scope, so its context never inherits a request's tenant.
        services.AddSingleton<Users.CustomerProfileMerger>();

        services.AddSingleton(serviceProvider =>
        {
            var options = serviceProvider.GetRequiredService<IOptions<ConnectionStringOptions>>().Value;
            return NpgsqlDataSource.Create(options.Postgres);
        });

        // One tenant per scope (request or job unit); the DbContext filters by it.
        services.AddScoped<CookTenant>();
        services.AddScoped<ICookTenant>(serviceProvider => serviceProvider.GetRequiredService<CookTenant>());

        services.AddDbContext<OshpazimDbContext>((serviceProvider, options) => options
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
