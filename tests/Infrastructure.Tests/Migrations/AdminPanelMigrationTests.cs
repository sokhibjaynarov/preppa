using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Infrastructure.Tests.Migrations;

/// <summary>
/// Step 14 (<c>AdminPanel</c>): broadcasts get a status (old and new rows start as a draft) and a recipient count of 0;
/// impersonation sessions need a reason of 3 to 500 characters and a unique code hash. Own database, migrated to the
/// step 12 schema first.
/// </summary>
public sealed class AdminPanelMigrationTests(PostgresFixture fixture)
{
    private const string Before = "20261205125020_ReportIndexes";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Broadcast_DraftDefaults()
    {
        var name = $"migration_{Guid.NewGuid():N}";
        await ExecuteAsync(fixture.ConnectionString, $"CREATE DATABASE {name}");
        var connectionString = new NpgsqlConnectionStringBuilder(fixture.ConnectionString) { Database = name }.ConnectionString;
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Postgres"] = connectionString })
            .Build();
        await using var services = new ServiceCollection().AddSingleton<IConfiguration>(configuration).AddInfrastructure()
            .BuildServiceProvider(validateScopes: true);
        await using (var scope = services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().GetService<IMigrator>().MigrateAsync(Before, Ct);
        }

        await ExecuteAsync(connectionString, """
            INSERT INTO users (id, first_name, language, telegram_user_id) VALUES (940001, 'Owner', 'uz', 940001);
            INSERT INTO admin_users (id, user_id, role) VALUES (940001, 940001, 'owner');
            INSERT INTO broadcasts (id, text, audience, sent_count, failed_count, created_by) VALUES (940001, 'Eski', '{}', 0, 0, 940001);
            """);

        await using (var scope = services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().Database.MigrateAsync(Ct);
        }

        Assert.Equal("draft|0", await ScalarAsync(connectionString, "SELECT status || '|' || recipient_count FROM broadcasts WHERE id = 940001"));
        await ExecuteAsync(connectionString, "INSERT INTO broadcasts (id, text, audience, sent_count, failed_count, created_by) VALUES (940002, 'Yangi', '{}', 0, 0, 940001)");
        Assert.Equal("draft|0", await ScalarAsync(connectionString, "SELECT status || '|' || recipient_count FROM broadcasts WHERE id = 940002"));

        var badStatus = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(connectionString,
            "INSERT INTO broadcasts (text, audience, sent_count, failed_count, created_by, status) VALUES ('x', '{}', 0, 0, 940001, 'queued')"));
        Assert.Equal(PostgresErrorCodes.CheckViolation, badStatus.SqlState);

        await ExecuteAsync(connectionString, """
            INSERT INTO users (id, first_name, language, telegram_user_id) VALUES (940002, 'Aziza', 'uz', 940002);
            INSERT INTO cooks (id, owner_user_id, display_name, status, work_days, credit_allowed, credit_block, default_delivery_fee)
                VALUES (940001, 940002, 'Aziza oshxonasi', 'active', '{1,2,3,4,5}', true, false, 0);
            """);
        foreach (var reason in new[] { "ab", new string('x', 501) })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(connectionString, $"""
                INSERT INTO impersonation_sessions (admin_user_id, admin_role, cook_id, reason, can_write, code_hash, code_expires_at, expires_at)
                VALUES (940001, 'owner', 940001, '{reason}', false, 'h-{reason.Length}', now(), now())
                """));
            Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);
        }

        const string insert = """
            INSERT INTO impersonation_sessions (admin_user_id, admin_role, cook_id, reason, can_write, code_hash, code_expires_at, expires_at)
            VALUES (940001, 'owner', 940001, 'Yordam so''rovi', false, 'same-hash', now(), now())
            """;
        await ExecuteAsync(connectionString, insert);
        var duplicate = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(connectionString, insert));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, duplicate.SqlState);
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
