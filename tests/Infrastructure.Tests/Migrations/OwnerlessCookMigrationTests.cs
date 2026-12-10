using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Infrastructure.Tests.Migrations;

/// <summary>
/// Cook handover PR1 (<c>OwnerlessCook</c>, docs/superpowers/specs/2026-12-10-cook-handover.md): <c>cooks.owner_user_id</c>
/// may be null and still references <c>users</c>. Rolling back puts NOT NULL back, and refuses while a cook without an
/// owner exists instead of inventing one. Each test has its own database.
/// </summary>
public sealed class OwnerlessCookMigrationTests(PostgresFixture fixture)
{
    private const string Before = "20261209162859_DeliveryTermsAndPickup";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Up_OldCooksKeepTheirOwner_AndANewCookMayHaveNone()
    {
        await using var database = await DatabaseAsync();
        await database.Migrator.MigrateAsync(Before, Ct);
        await ExecuteAsync(database.ConnectionString, """
            INSERT INTO users (id, first_name, language, telegram_user_id) VALUES (950001, 'Aziza', 'uz', 950001);
            INSERT INTO cooks (id, owner_user_id, display_name, status, work_days) VALUES (950001, 950001, 'Aziza oshxonasi', 'active', '{1,2,3,4,5}');
            """);

        await database.Migrator.MigrateAsync(null, Ct);

        Assert.Equal("950001", await ScalarAsync(database.ConnectionString, "SELECT owner_user_id FROM cooks WHERE id = 950001"));
        await ExecuteAsync(database.ConnectionString,
            "INSERT INTO cooks (id, owner_user_id, display_name, status, work_days, source) VALUES (950002, NULL, 'Ixlos food', 'trial', '{1,2,3,4,5}', 'admin')");
        Assert.Equal("YES", await ScalarAsync(database.ConnectionString,
            "SELECT is_nullable FROM information_schema.columns WHERE table_name = 'cooks' AND column_name = 'owner_user_id'"));
    }

    [Fact]
    public async Task Down_WithAnOwnerlessCook_ExplainsAndChangesNothing()
    {
        await using var database = await DatabaseAsync();
        await database.Migrator.MigrateAsync(null, Ct);
        await ExecuteAsync(database.ConnectionString,
            "INSERT INTO cooks (id, owner_user_id, display_name, status, work_days) VALUES (950003, NULL, 'Ixlos food', 'trial', '{1,2,3,4,5}')");

        var refused = await Assert.ThrowsAnyAsync<Exception>(() => database.Migrator.MigrateAsync(Before, Ct));

        Assert.Contains("OwnerlessCook Down", refused.ToString(), StringComparison.Ordinal);
        Assert.Equal("YES", await ScalarAsync(database.ConnectionString,
            "SELECT is_nullable FROM information_schema.columns WHERE table_name = 'cooks' AND column_name = 'owner_user_id'"));
    }

    [Fact]
    public async Task Down_WithoutOwnerlessCooks_PutsNotNullBack_WithNoDefault()
    {
        await using var database = await DatabaseAsync();
        await database.Migrator.MigrateAsync(null, Ct);

        await database.Migrator.MigrateAsync(Before, Ct);

        Assert.Equal("NO|", await ScalarAsync(database.ConnectionString,
            "SELECT is_nullable || '|' || coalesce(column_default, '') FROM information_schema.columns WHERE table_name = 'cooks' AND column_name = 'owner_user_id'"));
    }

    /// <summary>A new, empty database and the migrator for it (nothing applied yet).</summary>
    private async Task<MigrationDatabase> DatabaseAsync()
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
        return new MigrationDatabase(connectionString, db.GetService<IMigrator>(), scope, services);
    }

    private sealed class MigrationDatabase(string connectionString, IMigrator migrator, AsyncServiceScope scope, ServiceProvider services) : IAsyncDisposable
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
