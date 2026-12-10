using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Infrastructure.Tests.Migrations;

/// <summary>
/// <c>cooks.default_delivery_fee_set_at</c> (the start checklist's delivery-fee step): a cook that already has a fee above
/// 0 counts as having set it; the default 0 does not. Runs on a database of its own, migrated to the address step first.
/// </summary>
public sealed class DeliveryFeeSetMigrationTests(PostgresFixture fixture)
{
    /// <summary>Step 19 (<c>DeliveryTermsAndPickup</c>) drops the fee columns this test reads, so it stops just before.</summary>
    private const string BeforeDeliveryTerms = "20261209111626_OtherOpenDaysText";

    private const string Before = "20261205065824_Addresses";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ACookWithAFeeCountsAsSet_TheDefaultZeroDoesNot()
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
            INSERT INTO users (id, first_name, language, telegram_user_id) VALUES (910001, 'Aziza', 'uz', 910001), (910002, 'Bek', 'uz', 910002);
            INSERT INTO cooks (id, owner_user_id, display_name, status, work_days, credit_allowed, credit_block, default_delivery_fee)
                VALUES (910001, 910001, 'Aziza oshxonasi', 'active', '{1,2,3,4,5}', false, false, 8000),
                       (910002, 910002, 'Bek oshxonasi', 'active', '{1,2,3,4,5}', false, false, 0);
            """);

        await using (var scope = services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().GetService<IMigrator>().MigrateAsync(BeforeDeliveryTerms, Ct);
        }

        Assert.Equal("true|false", await ScalarAsync(connectionString,
            "SELECT string_agg((default_delivery_fee_set_at IS NOT NULL)::text, '|' ORDER BY id) FROM cooks WHERE id IN (910001, 910002)"));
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
