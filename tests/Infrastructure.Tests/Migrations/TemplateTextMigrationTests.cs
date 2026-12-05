using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Infrastructure.Tests.Migrations;

/// <summary>
/// Step 15 (owner's clarification 1): a migration that changes shared template texts (<c>AddressDetailTexts</c>, D1)
/// changes a row only while it still has the old standard text. A text the owner edited in the admin panel stays, and
/// the migrator logs a warning naming its key. Rolling back uses the same guard. Each test has its own database: the
/// fixture database is shared and other tests read its templates.
/// </summary>
public sealed class TemplateTextMigrationTests(PostgresFixture fixture)
{
    private const string Before = "20261205175510_AdminPanel";

    private const string OwnerText = "Kirish: {value}";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AddressDetailTexts_ChangesStandardRows_KeepsTheOwnersEdit_AndLogsIt()
    {
        await using var database = await DatabaseAsync();
        await database.MigrateToAsync(Before);
        await OwnerEditsAsync(database.ConnectionString, "cook.summary.entrance", "uz", OwnerText);

        await database.Services.ApplyMigrationsAsync(Ct);

        Assert.Equal(OwnerText, await TextAsync(database.ConnectionString, "cook.summary.entrance", "uz"));
        Assert.Equal("xonadon {value}", await TextAsync(database.ConnectionString, "cook.summary.apartment", "uz"));
        Assert.Equal("{value} этаж", await TextAsync(database.ConnectionString, "cook.summary.floor", "ru"));
        Assert.Equal("подъезд {value}", await TextAsync(database.ConnectionString, "cook.summary.entrance", "ru"));
        Assert.Equal("{value}-qavat", await TextAsync(database.ConnectionString, "cook.summary.floor", "uz"));

        var warning = Assert.Single(database.Logs.Entries, entry => entry.Level == LogLevel.Warning && entry.Category == typeof(DatabaseMigrator).FullName);
        Assert.Contains("cook.summary.entrance", warning.Message, StringComparison.Ordinal);
        Assert.Contains("AddressDetailTexts", warning.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(OwnerText, warning.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AddressDetailTexts_FreshDatabase_NoWarning()
    {
        await using var database = await DatabaseAsync();

        await database.Services.ApplyMigrationsAsync(Ct);

        Assert.Equal("kirish {value}", await TextAsync(database.ConnectionString, "cook.summary.entrance", "uz"));
        Assert.DoesNotContain(database.Logs.Entries, entry => entry.Category == typeof(DatabaseMigrator).FullName);
    }

    [Fact]
    public async Task AddressDetailTexts_Down_RestoresStandardRows_KeepsTheOwnersEdit()
    {
        await using var database = await DatabaseAsync();
        await database.Services.ApplyMigrationsAsync(Ct);
        await OwnerEditsAsync(database.ConnectionString, "cook.summary.apartment", "uz", "Xonadon: {value}");

        await database.MigrateToAsync(Before);

        Assert.Equal("{value}-kirish", await TextAsync(database.ConnectionString, "cook.summary.entrance", "uz"));
        Assert.Equal("этаж {value}", await TextAsync(database.ConnectionString, "cook.summary.floor", "ru"));
        Assert.Equal("Xonadon: {value}", await TextAsync(database.ConnectionString, "cook.summary.apartment", "uz"));
    }

    /// <summary>A new, empty database and the API's services over it, with every log entry kept. Dropped on dispose.</summary>
    private async Task<MigrationDatabase> DatabaseAsync()
    {
        var name = $"templates_{Guid.NewGuid():N}";
        await ExecuteAsync(fixture.ConnectionString, $"CREATE DATABASE {name}");
        var connectionString = new NpgsqlConnectionStringBuilder(fixture.ConnectionString) { Database = name }.ConnectionString;
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Postgres"] = connectionString })
            .Build();
        var logs = new CapturingLogs();
        var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(configuration)
            .AddLogging(logging => logging.AddProvider(logs))
            .AddInfrastructure()
            .BuildServiceProvider(validateScopes: true);
        return new MigrationDatabase(fixture.ConnectionString, name, connectionString, services, logs);
    }

    /// <summary>What an owner's edit in the admin panel does to a shared template row.</summary>
    private static Task OwnerEditsAsync(string connectionString, string key, string lang, string text) => ExecuteAsync(connectionString,
        $"UPDATE message_templates SET text = '{text}' WHERE cook_id IS NULL AND key = '{key}' AND lang = '{lang}'");

    private static async Task<string?> TextAsync(string connectionString, string key, string lang)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand("SELECT text FROM message_templates WHERE cook_id IS NULL AND key = @key AND lang = @lang", connection);
        command.Parameters.AddWithValue("key", key);
        command.Parameters.AddWithValue("lang", lang);
        return (string?)await command.ExecuteScalarAsync(Ct);
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private sealed class MigrationDatabase(
        string serverConnectionString, string name, string connectionString, ServiceProvider services, CapturingLogs logs) : IAsyncDisposable
    {
        public string ConnectionString => connectionString;

        public ServiceProvider Services => services;

        public CapturingLogs Logs => logs;

        public async Task MigrateToAsync(string migration)
        {
            await using var scope = services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().GetService<IMigrator>().MigrateAsync(migration, Ct);
        }

        public async ValueTask DisposeAsync()
        {
            await services.DisposeAsync();
            await ExecuteAsync(serverConnectionString, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    private sealed record LogEntry(LogLevel Level, string Category, string Message);

    private sealed class CapturingLogs : ILoggerProvider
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
}
