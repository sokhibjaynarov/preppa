using Microsoft.Extensions.Configuration;
using Npgsql;
using Preppa.Api.Cli;

namespace Preppa.Api.Tests.Cli;

/// <summary>
/// A database whose history stops among the migrations that the baseline joined (SPEC "Migratsiyalar"): both ways to
/// migrate refuse it with the same error, which says what to do (<c>BaselineTests</c> has the other cases).
/// </summary>
public sealed class OldDatabaseTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary><c>update.sh</c> goes by the exit code: anything but 0 keeps the old release running.</summary>
    [Fact]
    public async Task Migrate_ExitsWithOne_AndWritesNothing()
    {
        var connectionString = await OldDatabaseAsync();

        var exitCode = await Preppa.Api.Cli.Cli.RunAsync([MigrateCommand.Name], configuration => configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:Postgres"] = connectionString,
                ["Telegram:TokenEncryptionKey"] = TestSettings.TelegramTokenEncryptionKey,
                ["Telegram:PlatformBotToken"] = TestSettings.TelegramPlatformBotToken,
                ["Logging:LogLevel:Default"] = "None", // an expected "migrate failed: …" does not belong in the run's output
            }));

        Assert.Equal(1, exitCode);
        Assert.Equal(1L, await TablesAsync(connectionString));
    }

    [Fact]
    public async Task TheApi_DoesNotStart_AndWritesNothing()
    {
        var connectionString = await OldDatabaseAsync();
        await using var api = new ApiFactory(
            connectionString, new Dictionary<string, string?> { ["Database:ApplyMigrationsOnStartup"] = "true" });

        var refused = Assert.Throws<InvalidOperationException>(() => api.Services);

        Assert.Contains("stops at 20261203072413_InitialSchema", refused.Message, StringComparison.Ordinal);
        Assert.Equal(1L, await TablesAsync(connectionString));
    }

    /// <summary>The least such a database can be: its history, with the first of the old migrations.</summary>
    private async Task<string> OldDatabaseAsync()
    {
        var name = "old_" + Guid.NewGuid().ToString("N")[..12];
        await ExecuteAsync(fixture.ConnectionString, $"CREATE DATABASE {name}");
        var connectionString = new NpgsqlConnectionStringBuilder(fixture.ConnectionString) { Database = name }.ConnectionString;
        await ExecuteAsync(connectionString, """
            CREATE TABLE "__EFMigrationsHistory" (migration_id character varying(150) PRIMARY KEY, product_version character varying(32) NOT NULL);
            INSERT INTO "__EFMigrationsHistory" (migration_id, product_version) VALUES ('20261203072413_InitialSchema', '10.0.15');
            """);
        return connectionString;
    }

    /// <summary>Every table of every schema of ours (Hangfire's too): only the history was there.</summary>
    private static async Task<object?> TablesAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var count = new NpgsqlCommand(
            "SELECT count(*) FROM pg_tables WHERE schemaname NOT IN ('pg_catalog', 'information_schema')", connection);
        return await count.ExecuteScalarAsync(Ct);
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Ct);
    }
}
