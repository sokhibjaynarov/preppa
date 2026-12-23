using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Preppa.Api.Cli;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Api.Tests.Cli;

/// <summary>
/// The deploy's <c>migrate</c> runs while the previous release still serves: when a table is in use it gives way and
/// tries again instead of holding every query on that table behind itself; its own statements have no time limit.
/// Each test has its own database, one migration behind.
/// </summary>
public sealed class MigrateCommandTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static IHost Host(string command, string connectionString) => Preppa.Api.Cli.Cli.BuildHost(command, configuration => configuration.AddInMemoryCollection(
        new Dictionary<string, string?>
        {
            ["ConnectionStrings:Postgres"] = connectionString,
            ["Telegram:TokenEncryptionKey"] = TestSettings.TelegramTokenEncryptionKey,
            ["Telegram:PlatformBotToken"] = TestSettings.TelegramPlatformBotToken,
        }));

    [Fact]
    public async Task ATableInUse_DelaysTheMigration_NotTheReaders()
    {
        var connectionString = await OneMigrationBehindAsync();
        using var host = Host(MigrateCommand.Name, connectionString);

        // A transaction that has read the table (a backup, a slow report): the migration's lock must wait for it.
        await using var reader = await OpenAsync(connectionString);
        await using var transaction = await reader.BeginTransactionAsync(Ct);
        await ReadAsync(reader);

        var migrate = MigrateCommand.RunAsync(host.Services, new MigrationRetry(50, TimeSpan.FromMilliseconds(200)), Ct);
        await WaitUntilWaitingForALockAsync(connectionString);

        await using var visitor = await OpenAsync(connectionString);
        var clock = Stopwatch.StartNew();
        await ReadAsync(visitor);
        Assert.InRange(clock.Elapsed, TimeSpan.Zero, MigrateCommand.LockTimeout + TimeSpan.FromSeconds(2));
        Assert.False(migrate.IsCompleted);

        await transaction.CommitAsync(Ct);
        Assert.Equal(0, await migrate);
        Assert.Empty(await PendingAsync(host.Services));
    }

    [Fact]
    public async Task ATableNeverFreed_FailsTheMigration_AndChangesNothing()
    {
        var connectionString = await OneMigrationBehindAsync();
        using var host = Host(MigrateCommand.Name, connectionString);
        await using var reader = await OpenAsync(connectionString);
        await using var transaction = await reader.BeginTransactionAsync(Ct);
        await ReadAsync(reader);

        Assert.Equal(1, await MigrateCommand.RunAsync(host.Services, new MigrationRetry(2, TimeSpan.FromMilliseconds(100)), Ct));

        await transaction.CommitAsync(Ct);
        Assert.Single(await PendingAsync(host.Services));
    }

    [Fact]
    public async Task OnlyMigrate_HasNoStatementTimeLimit_AndALockTimeout()
    {
        // Production's connection string limits the API's statements (deploy/prod/docker-compose.yml).
        var limited = new NpgsqlConnectionStringBuilder(fixture.ConnectionString) { Options = "-c statement_timeout=60s" }.ConnectionString;

        using var migrate = Host(MigrateCommand.Name, limited);
        Assert.Equal("0", await ShowAsync(migrate.Services, "statement_timeout"));
        Assert.Equal("3s", await ShowAsync(migrate.Services, "lock_timeout"));

        using var check = Host(CheckWebhookCommand.Name, limited);
        Assert.Equal("1min", await ShowAsync(check.Services, "statement_timeout"));
        Assert.Equal("0", await ShowAsync(check.Services, "lock_timeout"));
    }

    [Fact]
    public async Task QueryStatistics_AreCreated_WhereTheRoleMay()
    {
        const string exists = "SELECT count(*) FROM pg_extension WHERE extname = 'pg_stat_statements'";

        var connectionString = await OneMigrationBehindAsync();
        using (var host = Host(MigrateCommand.Name, connectionString))
        {
            Assert.Equal(0, await MigrateCommand.RunAsync(host.Services, Ct));
        }

        Assert.Equal(1L, await ScalarAsync(connectionString, exists));

        // Not a superuser: no statistics, and the deploy goes on.
        var role = $"plain_{Guid.NewGuid():N}";
        await ScalarAsync(fixture.ConnectionString, $"CREATE ROLE {role} LOGIN PASSWORD 'plain'");
        await ScalarAsync(fixture.ConnectionString, $"CREATE DATABASE {role} OWNER {role}");
        var plain = new NpgsqlConnectionStringBuilder(fixture.ConnectionString) { Database = role, Username = role, Password = "plain" }.ConnectionString;
        using (var host = Host(MigrateCommand.Name, plain))
        {
            Assert.Equal(0, await MigrateCommand.RunAsync(host.Services, Ct));
            Assert.Empty(await PendingAsync(host.Services));
        }

        Assert.Equal(0L, await ScalarAsync(plain, exists));
    }

    private async Task<string> OneMigrationBehindAsync()
    {
        var name = $"migrate_{Guid.NewGuid():N}";
        await ScalarAsync(fixture.ConnectionString, $"CREATE DATABASE {name}");
        var connectionString = new NpgsqlConnectionStringBuilder(fixture.ConnectionString) { Database = name }.ConnectionString;
        using var host = Host(CheckWebhookCommand.Name, connectionString);
        await using var scope = host.Services.CreateAsyncScope();
        var migrations = scope.ServiceProvider.GetRequiredService<PreppaDbContext>().Database.GetMigrations().ToList();
        await host.Services.ApplyMigrationsAsync(Ct, migrations[^2]);
        return connectionString;
    }

    private static async Task<List<string>> PendingAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<PreppaDbContext>().Database.GetPendingMigrationsAsync(Ct)).ToList();
    }

    private static async Task<NpgsqlConnection> OpenAsync(string connectionString)
    {
        var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        return connection;
    }

    private static async Task ReadAsync(NpgsqlConnection connection)
    {
        await using var command = new NpgsqlCommand("SELECT count(*) FROM \"__EFMigrationsHistory\"", connection);
        await command.ExecuteScalarAsync(Ct);
    }

    private static async Task WaitUntilWaitingForALockAsync(string connectionString)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            if (await ScalarAsync(connectionString, "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'") is 1L)
            {
                return;
            }

            await Task.Delay(50, Ct);
        }

        Assert.Fail("the migration never waited for the table");
    }

    private static async Task<string?> ShowAsync(IServiceProvider services, string setting)
    {
        await using var command = services.GetRequiredService<NpgsqlDataSource>().CreateCommand($"SHOW {setting}");
        return (string?)await command.ExecuteScalarAsync(Ct);
    }

    private static async Task<object?> ScalarAsync(string connectionString, string sql)
    {
        await using var connection = await OpenAsync(connectionString);
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync(Ct);
    }
}
