using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Migrations;

namespace Oshpazim.Infrastructure.Tests.Migrations;

/// <summary>
/// Step 15 (owner's clarification 1): a migration that changes shared template texts (<c>AddressDetailTexts</c>, D1;
/// <c>CustomerDebtReminderOptOut</c>, D4) changes a row only while it still has the old standard text. A text the owner edited in the admin panel stays, and
/// the migrator logs a warning naming its key. Rolling back uses the same guard. Each test has its own database: the
/// fixture database is shared and other tests read its templates.
/// </summary>
public sealed class TemplateTextMigrationTests(PostgresFixture fixture)
{
    private const string Before = "20261205175510_AdminPanel";

    private const string BeforeOptOut = "20261205193524_AddressDetailTexts";

    private const string OwnerText = "Kirish: {value}";

    private const string OwnerReminder = "{cook}: долг {amount} сум.{card}";

    private const string ReminderUz = "{cook}: eslatma. Qarzingiz {amount} so'm.{card}\n\nBu eslatmani Mini App → Profil'da o'chirishingiz mumkin.";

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
    public async Task TextMigrations_FreshDatabase_NoWarning()
    {
        await using var database = await DatabaseAsync();

        await database.Services.ApplyMigrationsAsync(Ct);

        Assert.Equal("kirish {value}", await TextAsync(database.ConnectionString, "cook.summary.entrance", "uz"));
        Assert.Equal(ReminderUz, await TextAsync(database.ConnectionString, "bot.debt_reminder", "uz"));
        Assert.DoesNotContain(database.Logs.Entries, entry => entry.Category == typeof(DatabaseMigrator).FullName);
    }

    /// <summary>
    /// Step 15 (D4): <c>CustomerDebtReminderOptOut</c> adds <c>cook_customers.debt_reminders_enabled</c> (on for every
    /// existing customer) and the "turn it off in the profile" line to the standard weekly reminder; an owner's edited
    /// reminder stays, with a warning.
    /// </summary>
    [Fact]
    public async Task CustomerDebtReminderOptOut_AddsTheHintToStandardRows_KeepsTheOwnersEdit_TurnsExistingCustomersOn()
    {
        await using var database = await DatabaseAsync();
        await database.MigrateToAsync(BeforeOptOut);
        await OwnerEditsAsync(database.ConnectionString, "bot.debt_reminder", "ru", OwnerReminder);
        await ExecuteAsync(database.ConnectionString, """
            INSERT INTO users (id, first_name, language, telegram_user_id) VALUES (930001, 'Aziza', 'uz', 930001), (930002, 'Bek', 'uz', 930002);
            INSERT INTO cooks (id, owner_user_id, display_name, status, work_days, credit_allowed, credit_block, default_delivery_fee)
                VALUES (930001, 930001, 'Aziza oshxonasi', 'active', '{1,2,3,4,5}', true, false, 0);
            INSERT INTO cook_customers (id, cook_id, user_id, can_message, reminders_enabled) VALUES (930001, 930001, 930002, true, false);
            """);

        await database.Services.ApplyMigrationsAsync(Ct);

        Assert.Equal(ReminderUz, await TextAsync(database.ConnectionString, "bot.debt_reminder", "uz"));
        Assert.Equal(OwnerReminder, await TextAsync(database.ConnectionString, "bot.debt_reminder", "ru"));
        Assert.Equal("true", await ScalarAsync(database.ConnectionString, "SELECT debt_reminders_enabled::text FROM cook_customers WHERE id = 930001"));
        Assert.Equal(("true", "NO"), (
            await ScalarAsync(database.ConnectionString, ColumnSql("column_default")),
            await ScalarAsync(database.ConnectionString, ColumnSql("is_nullable"))));

        var warning = Assert.Single(database.Logs.Entries, entry => entry.Level == LogLevel.Warning && entry.Category == typeof(DatabaseMigrator).FullName);
        Assert.Contains("bot.debt_reminder", warning.Message, StringComparison.Ordinal);
        Assert.Contains("CustomerDebtReminderOptOut", warning.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(OwnerReminder, warning.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CustomerDebtReminderOptOut_Down_RemovesTheHintAndTheColumn_KeepsTheOwnersEdit()
    {
        await using var database = await DatabaseAsync();
        await database.Services.ApplyMigrationsAsync(Ct);
        await OwnerEditsAsync(database.ConnectionString, "bot.debt_reminder", "ru", OwnerReminder);

        await database.MigrateToAsync(BeforeOptOut);

        Assert.Equal("{cook}: eslatma. Qarzingiz {amount} so'm.{card}", await TextAsync(database.ConnectionString, "bot.debt_reminder", "uz"));
        Assert.Equal(OwnerReminder, await TextAsync(database.ConnectionString, "bot.debt_reminder", "ru"));
        Assert.Equal("0", await ScalarAsync(database.ConnectionString, ColumnSql("count(*)")));
    }

    /// <summary>
    /// Task 2's review: two pending migrations that change the same key and language leave it with the later one's text,
    /// so the kept-edit warning compares the row with that text (the earlier text is not the standard any more).
    /// </summary>
    [Fact]
    public void TwoPendingMigrations_ChangeOneKey_TheLaterTextIsTheStandard()
    {
        var byMigration = new Dictionary<Type, IReadOnlyList<TemplateTextChange>>
        {
            [typeof(FirstTextMigration)] = [new("bot.x", Language.Uz, "a", "b"), new("bot.y", Language.Ru, "c", "d")],
            [typeof(SecondTextMigration)] = [new("bot.x", Language.Uz, "b", "e")],
        };

        var changes = DatabaseMigrator.LastChanges(
            [("1_First", typeof(FirstTextMigration)), ("2_Schema", typeof(object)), ("3_Second", typeof(SecondTextMigration))], byMigration);

        Assert.Equal(
            [("3_Second", "bot.x", Language.Uz, "e"), ("1_First", "bot.y", Language.Ru, "d")],
            changes.Select(row => (row.Migration, row.Change.Key, row.Change.Lang, row.Change.New)).OrderBy(row => row.Key, StringComparer.Ordinal));
    }

    /// <summary>A text migration that is not listed in <see cref="TemplateTextChanges.ByMigration"/> fails instead of changing nothing.</summary>
    [Fact]
    public void UnlistedTextMigration_Throws()
    {
        var error = Assert.Throws<InvalidOperationException>(() => new UnlistedTextMigration().UpOperations);
        Assert.Contains(nameof(UnlistedTextMigration), error.Message, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => new UnlistedTextMigration().DownOperations);
    }

    private static string ColumnSql(string select) =>
        $"SELECT {select}::text FROM information_schema.columns WHERE table_name = 'cook_customers' AND column_name = 'debt_reminders_enabled'";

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

    private static async Task<string?> ScalarAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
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

    private sealed class FirstTextMigration;

    private sealed class SecondTextMigration;

    /// <summary>A text migration someone forgot to list in <see cref="TemplateTextChanges.ByMigration"/>.</summary>
    private sealed class UnlistedTextMigration : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder) => TemplateTextChanges.Up(migrationBuilder, this);

        protected override void Down(MigrationBuilder migrationBuilder) => TemplateTextChanges.Down(migrationBuilder, this);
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
