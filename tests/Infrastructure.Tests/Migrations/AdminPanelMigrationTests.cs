using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Infrastructure.Tests.Migrations;

/// <summary>
/// Step 14 (<c>AdminPanel</c>, one migration after step 13's <c>CourierDelivery</c>): broadcasts get a status (old and new
/// rows start as a draft) and a recipient count of 0; impersonation sessions need a reason of 3 to 500 characters, a known
/// admin role and a unique code hash. A removed admin's broadcasts keep their rows with <c>created_by</c> NULL, so the
/// migration cannot go back to NOT NULL while such rows exist: rolling back says so instead of inventing an author.
/// Each test has its own database.
/// </summary>
public sealed class AdminPanelMigrationTests(PostgresFixture fixture)
{
    private const string Before = "20261205135146_CourierDelivery";

    private const string BeforeRemoveCredit = "20261207115855_SetTexts";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Broadcast_DraftDefaults()
    {
        await using var database = await DatabaseAsync();
        await database.Migrator.MigrateAsync(Before, Ct);

        await ExecuteAsync(database.ConnectionString, """
            INSERT INTO users (id, first_name, language, telegram_user_id) VALUES (940001, 'Owner', 'uz', 940001);
            INSERT INTO admin_users (id, user_id, role) VALUES (940001, 940001, 'owner');
            INSERT INTO broadcasts (id, text, audience, sent_count, failed_count, created_by) VALUES (940001, 'Eski', '{}', 0, 0, 940001);
            """);

        await database.Migrator.MigrateAsync(BeforeRemoveCredit, Ct); // the cook insert below names the credit columns

        Assert.Equal("draft|0", await ScalarAsync(database.ConnectionString, "SELECT status || '|' || recipient_count FROM broadcasts WHERE id = 940001"));
        await ExecuteAsync(database.ConnectionString, "INSERT INTO broadcasts (id, text, audience, sent_count, failed_count, created_by) VALUES (940002, 'Yangi', '{}', 0, 0, 940001)");
        Assert.Equal("draft|0", await ScalarAsync(database.ConnectionString, "SELECT status || '|' || recipient_count FROM broadcasts WHERE id = 940002"));

        var badStatus = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(database.ConnectionString,
            "INSERT INTO broadcasts (text, audience, sent_count, failed_count, created_by, status) VALUES ('x', '{}', 0, 0, 940001, 'queued')"));
        Assert.Equal(PostgresErrorCodes.CheckViolation, badStatus.SqlState);

        await ExecuteAsync(database.ConnectionString, """
            INSERT INTO users (id, first_name, language, telegram_user_id) VALUES (940002, 'Aziza', 'uz', 940002);
            INSERT INTO cooks (id, owner_user_id, display_name, status, work_days, credit_allowed, credit_block, default_delivery_fee)
                VALUES (940001, 940002, 'Aziza oshxonasi', 'active', '{1,2,3,4,5}', true, false, 0);
            """);
        foreach (var (reason, role) in new[] { ("ab", "owner"), (new string('x', 501), "owner"), ("Yordam so''rovi", "cook") })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(database.ConnectionString, $"""
                INSERT INTO impersonation_sessions (admin_user_id, admin_role, cook_id, reason, can_write, code_hash, code_expires_at, expires_at)
                VALUES (940001, '{role}', 940001, '{reason}', false, 'h-{reason.Length}-{role}', now(), now())
                """));
            Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);
        }

        const string insert = """
            INSERT INTO impersonation_sessions (admin_user_id, admin_role, cook_id, reason, can_write, code_hash, code_expires_at, expires_at)
            VALUES (940001, 'owner', 940001, 'Yordam so''rovi', false, 'same-hash', now(), now())
            """;
        await ExecuteAsync(database.ConnectionString, insert);
        var duplicate = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(database.ConnectionString, insert));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, duplicate.SqlState);
    }

    [Fact]
    public async Task Down_WithBroadcastOfRemovedAdmin_ExplainsAndChangesNothing()
    {
        await using var database = await DatabaseAsync();
        await database.Migrator.MigrateAsync(null, Ct);
        await ExecuteAsync(database.ConnectionString, "INSERT INTO broadcasts (text, audience, sent_count, failed_count, created_by) VALUES ('Eski', '{}', 0, 0, NULL)");

        var refused = await Assert.ThrowsAnyAsync<Exception>(() => database.Migrator.MigrateAsync(Before, Ct));

        Assert.Contains("AdminPanel cannot be rolled back", refused.ToString(), StringComparison.Ordinal);
        Assert.Equal("1", await ScalarAsync(database.ConnectionString, "SELECT count(*) FROM broadcasts WHERE created_by IS NULL"));
        Assert.Equal("impersonation_sessions", await ScalarAsync(database.ConnectionString, "SELECT to_regclass('impersonation_sessions')::text"));
    }

    [Fact]
    public async Task Down_WithoutSuchBroadcasts_Works()
    {
        await using var database = await DatabaseAsync();
        await database.Migrator.MigrateAsync(null, Ct);

        await database.Migrator.MigrateAsync(Before, Ct);

        // NOT NULL again, and no invented default author.
        Assert.Equal("NO|", await ScalarAsync(database.ConnectionString,
            "SELECT is_nullable || '|' || coalesce(column_default, '') FROM information_schema.columns WHERE table_name = 'broadcasts' AND column_name = 'created_by'"));
        Assert.Equal(string.Empty, await ScalarAsync(database.ConnectionString, "SELECT coalesce(to_regclass('impersonation_sessions')::text, '')"));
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
