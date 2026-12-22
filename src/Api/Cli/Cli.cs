using Microsoft.Extensions.DependencyInjection.Extensions;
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
        builder.Services.PostConfigure<ConnectionStringOptions>(options => options.Postgres = WithPoolSize(options.Postgres, PoolSize));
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

/// <summary><c>migrate</c>: applies pending EF Core migrations (the same path as the API's start-up option).</summary>
public static class MigrateCommand
{
    public const string Name = "migrate";

    public static async Task<int> RunAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        await services.ApplyMigrationsAsync(cancellationToken);
        Console.WriteLine("migrations applied");
        return 0;
    }
}
