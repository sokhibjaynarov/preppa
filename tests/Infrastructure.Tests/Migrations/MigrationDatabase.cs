using System.Collections.Concurrent;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Infrastructure.Tests.Migrations;

/// <summary>
/// A new, empty database of one test's own and the API's services over it, with every log entry kept. Dropped on dispose.
/// The fixture's database is shared and already migrated to the end, so a test of the migrations never uses it.
/// </summary>
internal sealed class MigrationDatabase : IAsyncDisposable
{
    private readonly string _serverConnectionString;
    private readonly string _name = $"migration_{Guid.NewGuid():N}";
    private readonly List<ServiceProvider> _built = [];

    private MigrationDatabase(string serverConnectionString)
    {
        _serverConnectionString = serverConnectionString;
        ConnectionString = new NpgsqlConnectionStringBuilder(serverConnectionString) { Database = _name }.ConnectionString;
        Services = BuildServices(migrations: null);
    }

    public string ConnectionString { get; }

    /// <summary>The API's services with the product's migrations.</summary>
    public ServiceProvider Services { get; }

    public CapturingLogs Logs { get; } = new();

    /// <summary>What <see cref="DatabaseMigrator"/> itself logged.</summary>
    public IEnumerable<LogEntry> MigratorLogs => Logs.Entries.Where(entry => entry.Category == typeof(DatabaseMigrator).FullName);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<MigrationDatabase> CreateAsync(PostgresFixture fixture)
    {
        var database = new MigrationDatabase(fixture.ConnectionString);
        await ExecuteAsync(fixture.ConnectionString, $"CREATE DATABASE {database._name}");
        return database;
    }

    /// <summary>The same services over this database, with the migrations of <paramref name="assembly"/> instead of the product's.</summary>
    public ServiceProvider ServicesWithMigrationsOf(Assembly assembly) => BuildServices(assembly);

    /// <summary>Up or down to <paramref name="migration"/> with EF alone, as <c>dotnet ef database update</c> does.</summary>
    public static async Task MigrateToAsync(ServiceProvider services, string migration)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<PreppaDbContext>().GetService<IMigrator>().MigrateAsync(migration, Ct);
    }

    public Task ExecuteAsync(string sql) => ExecuteAsync(ConnectionString, sql);

    public async Task<List<string>> ListAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var values = new List<string>();
        while (await reader.ReadAsync(Ct))
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }

    /// <summary>The migration ids in the database's history, oldest first.</summary>
    public Task<List<string>> HistoryAsync() =>
        ListAsync("""SELECT migration_id FROM "__EFMigrationsHistory" ORDER BY migration_id COLLATE "C" """);

    public async ValueTask DisposeAsync()
    {
        foreach (var services in _built)
        {
            await services.DisposeAsync();
        }

        await DropAsync();
    }

    public Task DropAsync() => ExecuteAsync(_serverConnectionString, $"DROP DATABASE IF EXISTS {_name} WITH (FORCE)");

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private ServiceProvider BuildServices(Assembly? migrations)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Postgres"] = ConnectionString })
            .Build();
        var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(configuration)
            .AddLogging(logging => logging.AddProvider(Logs))
            .AddInfrastructure();
        if (migrations is not null)
        {
            services.ConfigureDbContext<PreppaDbContext>(options => options.UseNpgsql(npgsql => npgsql.MigrationsAssembly(migrations)));
        }

        var built = services.BuildServiceProvider(validateScopes: true);
        _built.Add(built);
        return built;
    }
}

internal sealed record LogEntry(LogLevel Level, string Category, string Message);

internal sealed class CapturingLogs : ILoggerProvider
{
    private readonly ConcurrentQueue<LogEntry> _entries = new();

    public IReadOnlyCollection<LogEntry> Entries => _entries.ToArray();

    public ILogger CreateLogger(string categoryName) => new Logger(categoryName, _entries);

    public void Dispose()
    {
    }

    private sealed class Logger(string category, ConcurrentQueue<LogEntry> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            entries.Enqueue(new LogEntry(logLevel, category, formatter(state, exception)));
    }
}
