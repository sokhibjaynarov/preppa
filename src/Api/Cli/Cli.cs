using System.Globalization;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Npgsql;
using Preppa.Infrastructure;
using Preppa.Infrastructure.Backups;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Api.Cli;

/// <summary>
/// One-off commands of the API image, run by <c>deploy/update.sh</c> in a container beside the running API
/// (<c>docker compose run --rm api &lt;command&gt;</c>): <c>migrate</c>, <c>backup</c>, <c>check-webhook</c>.
/// A command host has the infrastructure services only: no Hangfire, no hosted service (bot workers, outbox, menu
/// posts), so a one-off container never sends a message or runs a job beside the live API. Its database pool is
/// <see cref="PoolSize"/> connections (SPEC "Production deploy": the deploy stays under <c>max_connections = 40</c>).
/// </summary>
public static class Cli
{
    public const int PoolSize = 2;

    public static readonly IReadOnlySet<string> Commands = new HashSet<string>(StringComparer.Ordinal)
    {
        MigrateCommand.Name,
        BackupCommand.Name,
        CheckWebhookCommand.Name,
    };

    public static bool Handles(string[] args) => args.Length > 0 && Commands.Contains(args[0]);

    /// <param name="configure">Extra configuration of the command host; only tests pass it.</param>
    /// <returns>The process exit code: 0 success, 1 failure, 2 usage.</returns>
    public static async Task<int> RunAsync(string[] args, Action<IConfigurationBuilder>? configure = null)
    {
        using var host = BuildHost(args[0], configure);
        var cancellation = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cancellation.Cancel();
        };

        var services = host.Services;
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("Preppa.Cli");
        try
        {
            return args[0] switch
            {
                MigrateCommand.Name => await MigrateCommand.RunAsync(services, cancellation.Token),
                BackupCommand.Name => await BackupCommand.RunAsync(services, args[1..], cancellation.Token),
                CheckWebhookCommand.Name => await CheckWebhookCommand.RunAsync(services, args[1..], cancellation.Token),
                _ => 2,
            };
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The type and message only: a connection error names the host, never the password.
            logger.LogError("{Command} failed: {ErrorType}: {Message}", args[0], exception.GetType().Name, exception.Message);
            return 1;
        }
    }

    /// <summary>The command host (not started: it has no hosted service to start). Tests pass extra configuration.</summary>
    public static IHost BuildHost(string command, Action<IConfigurationBuilder>? configure)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            ContentRootPath = AppContext.BaseDirectory,
            ApplicationName = typeof(Cli).Assembly.GetName().Name,
        });
        configure?.Invoke(builder.Configuration);
        builder.Logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.Warning);

        builder.Services.AddInfrastructure();
        builder.Services.PostConfigure<ConnectionStringOptions>(options =>
        {
            options.Postgres = WithPoolSize(options.Postgres, PoolSize);
            if (command == MigrateCommand.Name)
            {
                options.Postgres = MigrateCommand.Connection(options.Postgres);
            }
        });
        if (command == CheckWebhookCommand.Name)
        {
            builder.Services.AddSingleton<Telegram.MiniAppLinks>();
        }

        builder.Services.AddPreppaBackups();

        // AddHealthChecks brings its publisher's hosted service; a command host runs none.
        builder.Services.RemoveAll<IHostedService>();
        return builder.Build();
    }

    /// <summary>The connection string with its pool capped at <paramref name="size"/> connections.</summary>
    public static string WithPoolSize(string connectionString, int size) =>
        string.IsNullOrWhiteSpace(connectionString)
            ? connectionString
            : new NpgsqlConnectionStringBuilder(connectionString) { MaxPoolSize = size, MinPoolSize = 0 }.ConnectionString;
}

/// <summary>How often <c>migrate</c> tries to get the tables it needs.</summary>
public sealed record MigrationRetry(int Attempts, TimeSpan Pause);

/// <summary>
/// <c>migrate</c>: applies pending EF Core migrations (the same path as the API's start-up option) while the previous
/// release still serves. A migration waiting for a table in use (a backup, a slow report) holds every later query on
/// that table behind itself, so each attempt waits <see cref="LockTimeout"/>, rolls back and lets them through before the
/// next: the deploy is delayed, not the site. With <c>Database:AppPassword</c> it brings the API's restricted role up to
/// date too (<see cref="AppDatabaseRole"/>). Then it creates <c>pg_stat_statements</c> where the role may.
/// </summary>
public static class MigrateCommand
{
    public const string Name = "migrate";

    public static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(3);

    /// <summary>About four minutes in all.</summary>
    public static readonly MigrationRetry Retry = new(20, TimeSpan.FromSeconds(10));

    public static Task<int> RunAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        RunAsync(services, Retry, cancellationToken);

    public static async Task<int> RunAsync(IServiceProvider services, MigrationRetry retry, CancellationToken cancellationToken)
    {
        var appPassword = services.GetRequiredService<IOptions<DatabaseOptions>>().Value.AppPassword;
        if (!string.IsNullOrEmpty(appPassword) && !AppDatabaseRole.IsPassword(appPassword))
        {
            Console.Error.WriteLine("migrate failed: POSTGRES_APP_PASSWORD must be 16 or more letters and digits (openssl rand -hex 32); nothing changed");
            return 1;
        }

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await services.ApplyMigrationsAsync(cancellationToken);
                if (!string.IsNullOrEmpty(appPassword))
                {
                    await AppDatabaseRole.CreateOrUpdateAsync(services.GetRequiredService<NpgsqlDataSource>(), appPassword, cancellationToken);
                    Console.WriteLine($"database role {AppDatabaseRole.Name} is up to date");
                }

                break;
            }
            catch (Exception exception) when (IsLockTimeout(exception))
            {
                if (attempt == retry.Attempts)
                {
                    Console.Error.WriteLine($"migrate failed: a table it needs was in use at every one of {Text(attempt)} attempts; the last migration was rolled back");
                    return 1;
                }

                Console.WriteLine($"a table the migration needs is in use: attempt {Text(attempt)} of {Text(retry.Attempts)} gave way");
                await Task.Delay(retry.Pause, cancellationToken);
            }
        }

        Console.WriteLine("migrations applied");
        await CreateQueryStatisticsAsync(services, cancellationToken);
        return 0;
    }

    /// <summary>
    /// The command's connection: a lock timeout, and no time limit for its statements, whatever limit the API's connection
    /// string sets (building an index takes as long as it takes).
    /// </summary>
    public static string Connection(string connectionString) =>
        string.IsNullOrWhiteSpace(connectionString)
            ? connectionString
            : new NpgsqlConnectionStringBuilder(connectionString)
            {
                Options = $"-c lock_timeout={Text((int)LockTimeout.TotalMilliseconds)} -c statement_timeout=0",
                CommandTimeout = 0,
            }.ConnectionString;

    /// <summary>Which queries take the time (docs/deploy/DEPLOY.md, "Sekin so'rovlar"). A deploy never depends on it.</summary>
    private static async Task CreateQueryStatisticsAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        try
        {
            await using var command = services.GetRequiredService<NpgsqlDataSource>().CreateCommand("CREATE EXTENSION IF NOT EXISTS pg_stat_statements");
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        catch (PostgresException exception)
        {
            Console.WriteLine($"pg_stat_statements was not created ({exception.SqlState}); the deploy goes on without it");
        }
    }

    private static bool IsLockTimeout(Exception exception) =>
        exception is PostgresException { SqlState: PostgresErrorCodes.LockNotAvailable }
        || (exception.InnerException is { } inner && IsLockTimeout(inner));

    private static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);
}
