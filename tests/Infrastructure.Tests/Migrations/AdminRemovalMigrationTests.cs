using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Infrastructure.Tests.Migrations;

/// <summary>
/// Step 14 (<c>AdminRemoval</c>): a removed admin's broadcasts keep their rows with <c>created_by</c> NULL, so the
/// migration cannot go back to NOT NULL while such rows exist. Rolling back says so instead of inventing an author.
/// Own database.
/// </summary>
public sealed class AdminRemovalMigrationTests(PostgresFixture fixture)
{
    private const string Previous = "20261205141219_AdminPanel";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Down_WithBroadcastOfRemovedAdmin_ExplainsAndChangesNothing()
    {
        await using var database = await MigratedAsync();
        await ExecuteAsync(database.ConnectionString, "INSERT INTO broadcasts (text, audience, sent_count, failed_count, created_by) VALUES ('Eski', '{}', 0, 0, NULL)");

        var refused = await Assert.ThrowsAnyAsync<Exception>(() => database.Migrator.MigrateAsync(Previous, Ct));

        Assert.Contains("AdminRemoval cannot be rolled back", refused.ToString(), StringComparison.Ordinal);
        Assert.Equal("1", await ScalarAsync(database.ConnectionString, "SELECT count(*) FROM broadcasts WHERE created_by IS NULL"));
    }

    [Fact]
    public async Task Down_WithoutSuchBroadcasts_Works()
    {
        await using var database = await MigratedAsync();

        await database.Migrator.MigrateAsync(Previous, Ct);

        Assert.Equal("NO", await ScalarAsync(database.ConnectionString,
            "SELECT is_nullable FROM information_schema.columns WHERE table_name = 'broadcasts' AND column_name = 'created_by'"));
    }

    private async Task<MigratedDatabase> MigratedAsync()
    {
        var name = $"migration_{Guid.NewGuid():N}";
        await ExecuteAsync(fixture.ConnectionString, $"CREATE DATABASE {name}");
        var connectionString = new NpgsqlConnectionStringBuilder(fixture.ConnectionString) { Database = name }.ConnectionString;
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Postgres"] = connectionString })
            .Build();
        var services = new ServiceCollection().AddSingleton<IConfiguration>(configuration).AddInfrastructure()
            .BuildServiceProvider(validateScopes: true);
        var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        await db.Database.MigrateAsync(Ct);
        return new MigratedDatabase(connectionString, db.GetService<IMigrator>(), scope, services);
    }

    private sealed class MigratedDatabase(string connectionString, IMigrator migrator, AsyncServiceScope scope, ServiceProvider services) : IAsyncDisposable
    {
        public string ConnectionString => connectionString;

        public IMigrator Migrator => migrator;

        public async ValueTask DisposeAsync()
        {
            await scope.DisposeAsync();
            await services.DisposeAsync();
        }
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<string?> ScalarAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        return (await command.ExecuteScalarAsync(Ct))?.ToString();
    }
}
