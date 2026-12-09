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

    private const string BeforeRemoveCredit = "20261207115855_SetTexts";

    private const string BeforeEnglish = "20261208071028_RemoveCredit";

    /// <summary>Step 19 drops the fee columns these tests seed and rewrites the welcome text again, so they stop before it.</summary>
    private const string BeforeDeliveryTerms = "20261209111626_OtherOpenDaysText";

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
        Assert.Null(await TextAsync(database.ConnectionString, "bot.debt_reminder", "uz")); // RemoveCredit dropped it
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

        await database.Services.ApplyMigrationsAsync(Ct, BeforeRemoveCredit);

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
        await database.Services.ApplyMigrationsAsync(Ct, BeforeRemoveCredit);
        await OwnerEditsAsync(database.ConnectionString, "bot.debt_reminder", "ru", OwnerReminder);

        await database.MigrateToAsync(BeforeOptOut);

        Assert.Equal("{cook}: eslatma. Qarzingiz {amount} so'm.{card}", await TextAsync(database.ConnectionString, "bot.debt_reminder", "uz"));
        Assert.Equal(OwnerReminder, await TextAsync(database.ConnectionString, "bot.debt_reminder", "ru"));
        Assert.Equal("0", await ScalarAsync(database.ConnectionString, ColumnSql("count(*)")));
    }

    /// <summary>
    /// Credit is gone (2026-12-07): <c>RemoveCredit</c> turns a credit order into cash, deletes the credit and debt-message
    /// texts (an owner's edit too: nothing sends them any more) and changes the standard welcome, keeping an owner's edit
    /// with a warning; <c>Down</c> brings the texts back.
    /// </summary>
    [Fact]
    public async Task RemoveCredit_CreditOrdersBecomeCash_DebtTextsGo_WelcomeChanges_KeepsTheOwnersEdit()
    {
        await using var database = await DatabaseAsync();
        await database.Services.ApplyMigrationsAsync(Ct, BeforeRemoveCredit);
        await OwnerEditsAsync(database.ConnectionString, "platform.welcome", "ru", "Привет!");
        await OwnerEditsAsync(database.ConnectionString, "bot.debt_statement", "uz", "Qarz: {amount}");
        await ExecuteAsync(database.ConnectionString, """
            INSERT INTO users (id, first_name, language, telegram_user_id) VALUES (950001, 'Aziza', 'uz', 950001), (950002, 'Bek', 'uz', 950002);
            INSERT INTO cooks (id, owner_user_id, display_name, status, work_days, credit_allowed, credit_block, default_delivery_fee)
                VALUES (950001, 950001, 'Aziza oshxonasi', 'active', '{1,2,3,4,5}', true, false, 0);
            INSERT INTO addresses (id, cook_id, kind, name, lat, lng, delivery_fee, active) VALUES (950001, 950001, 'shared', 'IT Park', 41.3, 69.2, 0, true);
            INSERT INTO cook_customers (id, cook_id, user_id, can_message, reminders_enabled, credit_limit) VALUES (950001, 950001, 950002, true, false, 50000);
            INSERT INTO daily_menus (id, cook_id, date, deadline_at, status, close_failures) VALUES (950001, 950001, '2026-12-01', '2026-12-01 06:00:00+00', 'open', 0);
            INSERT INTO orders (id, cook_id, menu_id, cook_customer_id, address_id, address_snapshot, created_by, status, subtotal,
                    delivery_fee, discount, total, payment_method, paid_status, client_request_id)
                VALUES (950001, 950001, 950001, 950001, 950001, '{"name":"IT Park"}', 950002, 'accepted', 30000, 0, 0, 30000,
                    'credit', 'unpaid', '00000000-0000-0000-0000-000000000951');
            """);

        await database.Services.ApplyMigrationsAsync(Ct, BeforeDeliveryTerms);

        Assert.Equal("cash", await ScalarAsync(database.ConnectionString, "SELECT payment_method FROM orders WHERE id = 950001"));
        Assert.Equal("0", await ScalarAsync(database.ConnectionString,
            "SELECT count(*)::text FROM message_templates WHERE key IN ('bot.debt.card', 'bot.debt.more', 'bot.debt.order_line', 'bot.debt_reminder', 'bot.debt_statement', 'cook.credit_limit_exceeded')"));
        Assert.Contains("bonus va to'lovlar", await TextAsync(database.ConnectionString, "platform.welcome", "uz"), StringComparison.Ordinal);
        Assert.Equal("Привет!", await TextAsync(database.ConnectionString, "platform.welcome", "ru"));
        Assert.Equal("0", await ScalarAsync(database.ConnectionString,
            "SELECT count(*)::text FROM information_schema.columns WHERE column_name IN ('credit_allowed', 'credit_block', 'credit_limit', 'credit_alert_sent_at', 'debt_reminders_enabled')"));
        var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(database.ConnectionString,
            "UPDATE orders SET payment_method = 'credit' WHERE id = 950001"));
        Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);
        var warning = Assert.Single(database.Logs.Entries, entry => entry.Level == LogLevel.Warning && entry.Category == typeof(DatabaseMigrator).FullName);
        Assert.Contains("platform.welcome", warning.Message, StringComparison.Ordinal);

        await database.MigrateToAsync(BeforeRemoveCredit);

        Assert.Equal(ReminderUz, await TextAsync(database.ConnectionString, "bot.debt_reminder", "uz"));
        Assert.Contains("{cook}: расчёт.", await TextAsync(database.ConnectionString, "bot.debt_statement", "ru"), StringComparison.Ordinal);
        Assert.Contains("bonus va qarzlar", await TextAsync(database.ConnectionString, "platform.welcome", "uz"), StringComparison.Ordinal);
        Assert.Equal("Привет!", await TextAsync(database.ConnectionString, "platform.welcome", "ru"));
    }

    /// <summary>
    /// Step 18: <c>English</c> lets users, groups and templates take <c>en</c>, writes an English row for every shared
    /// template, adds the third picker button and names English in the language question, keeping an owner's edit with a
    /// warning. <c>Down</c> removes every English row and moves English users and groups back to Uzbek.
    /// </summary>
    [Fact]
    public async Task English_AddsEnglishRows_ExtendsThePrompt_KeepsTheOwnersEdit_AndDownGoesBackToUzbek()
    {
        await using var database = await DatabaseAsync();
        await database.Services.ApplyMigrationsAsync(Ct, BeforeEnglish);
        await OwnerEditsAsync(database.ConnectionString, "bot.language_prompt", "ru", "Язык?");
        var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(database.ConnectionString,
            "INSERT INTO users (id, first_name, language, telegram_user_id) VALUES (960009, 'Early', 'en', 960009)"));
        Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);

        await database.Services.ApplyMigrationsAsync(Ct, BeforeDeliveryTerms);

        const string Prompt = "Tilni tanlang / Выберите язык / Choose a language";
        Assert.Equal(Prompt, await TextAsync(database.ConnectionString, "platform.language_prompt", "uz"));
        Assert.Equal(Prompt, await TextAsync(database.ConnectionString, "platform.language_prompt", "ru"));
        Assert.Equal(Prompt, await TextAsync(database.ConnectionString, "bot.language_prompt", "uz"));
        Assert.Equal("Язык?", await TextAsync(database.ConnectionString, "bot.language_prompt", "ru"));
        Assert.Equal("English", await TextAsync(database.ConnectionString, "language.button_en", "uz"));
        Assert.Equal("English", await TextAsync(database.ConnectionString, "language.button_en", "ru"));
        Assert.Equal("English", await TextAsync(database.ConnectionString, "language.button_en", "en"));
        Assert.Equal(
            await ScalarAsync(database.ConnectionString, "SELECT count(*)::text FROM message_templates WHERE cook_id IS NULL AND lang = 'uz'"),
            await ScalarAsync(database.ConnectionString, "SELECT count(*)::text FROM message_templates WHERE cook_id IS NULL AND lang = 'en'"));
        var warning = Assert.Single(database.Logs.Entries, entry => entry.Level == LogLevel.Warning && entry.Category == typeof(DatabaseMigrator).FullName);
        Assert.Contains("bot.language_prompt", warning.Message, StringComparison.Ordinal);

        await ExecuteAsync(database.ConnectionString, """
            INSERT INTO users (id, first_name, language, telegram_user_id) VALUES (960001, 'Aziza', 'en', 960001);
            INSERT INTO cooks (id, owner_user_id, display_name, status, work_days, default_delivery_fee)
                VALUES (960001, 960001, 'Aziza oshxonasi', 'active', '{1,2,3,4,5}', 0);
            INSERT INTO cook_bots (id, cook_id, bot_id, username, token_encrypted, webhook_secret, status, has_main_web_app)
                VALUES (960001, 960001, 960001, 'aziza_bot', '\x00'::bytea, 'secret', 'active', false);
            INSERT INTO tg_groups (id, cook_id, cook_bot_id, chat_id, title, bot_status, linked_at, language)
                VALUES (960001, 960001, 960001, -960001, 'IT Park', 'member', now(), 'en');
            INSERT INTO message_templates (cook_id, key, lang, text) VALUES (960001, 'bot.start', 'en', 'Hi!');
            """);

        await database.MigrateToAsync(BeforeEnglish);

        Assert.Equal("uz", await ScalarAsync(database.ConnectionString, "SELECT language FROM users WHERE id = 960001"));
        Assert.Equal("uz", await ScalarAsync(database.ConnectionString, "SELECT language FROM tg_groups WHERE id = 960001"));
        Assert.Equal("0", await ScalarAsync(database.ConnectionString,
            "SELECT count(*)::text FROM message_templates WHERE lang = 'en' OR key = 'language.button_en'"));
        Assert.Equal("Tilni tanlang / Выберите язык", await TextAsync(database.ConnectionString, "platform.language_prompt", "ru"));
        Assert.Equal("Язык?", await TextAsync(database.ConnectionString, "bot.language_prompt", "ru"));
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
