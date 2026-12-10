using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Infrastructure.Tests.Migrations;

/// <summary>
/// Step 9's migration renames offices to addresses in place (plan decision 2/3): an office, its group link, a
/// customer's default office and an order survive with their ids, floor_note lands in note, and the order gets its
/// address_snapshot. Runs on a database of its own, migrated to step 8 first.
/// </summary>
public sealed class AddressesMigrationTests(PostgresFixture fixture)
{
    /// <summary>Step 19 (<c>DeliveryTermsAndPickup</c>) drops the fee columns this test reads, so it stops just before.</summary>
    private const string BeforeDeliveryTerms = "20261209111626_OtherOpenDaysText";

    private const string Step8 = "20261204110605_OwnerBot";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task OfficeRowsBecomeSharedAddresses()
    {
        var connectionString = await CreateDatabaseAsync();
        await using var services = Services(connectionString);
        await using (var scope = services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
            await db.GetService<IMigrator>().MigrateAsync(Step8, Ct);
        }

        await ExecuteAsync(connectionString, """
            INSERT INTO users (id, first_name, language, telegram_user_id) VALUES (900001, 'Aziza', 'uz', 900001), (900002, 'Bek', 'uz', 900002);
            INSERT INTO cooks (id, owner_user_id, display_name, status, work_days, credit_allowed, credit_block)
                VALUES (900001, 900001, 'Aziza oshxonasi', 'active', '{1,2,3,4,5}', false, false);
            INSERT INTO offices (id, cook_id, name, address, lat, lng, floor_note, contact_name, contact_phone, delivery_fee, active)
                VALUES (900001, 900001, 'IT Park', 'Mirzo Ulug''bek 1', 41.34, 69.33, '3-qavat', 'Dilshod', '+998901234567', 5000, true);
            INSERT INTO cook_customers (id, cook_id, user_id, office_id, can_message, reminders_enabled)
                VALUES (900001, 900001, 900002, 900001, true, true);
            INSERT INTO daily_menus (id, cook_id, date, deadline_at, status, close_failures)
                VALUES (900001, 900001, '2026-12-01', '2026-12-01 06:00:00+00', 'closed', 0);
            INSERT INTO orders (id, cook_id, menu_id, cook_customer_id, office_id, created_by, status, subtotal, delivery_fee,
                    discount, total, payment_method, paid_status, client_request_id)
                VALUES (900001, 900001, 900001, 900001, 900001, 900002, 'delivered', 30000, 5000, 0, 35000, 'cash', 'unpaid',
                    '00000000-0000-0000-0000-000000000001');
            """);

        await using (var scope = services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
            await db.GetService<IMigrator>().MigrateAsync(BeforeDeliveryTerms, Ct);
        }

        Assert.Equal(
            "shared|IT Park|Mirzo Ulug'bek 1|3-qavat|5000",
            await ScalarAsync(connectionString, "SELECT concat_ws('|', kind, name, address_text, note, delivery_fee) FROM addresses WHERE id = 900001"));
        Assert.Equal("900001", await ScalarAsync(connectionString, "SELECT default_address_id::text FROM cook_customers WHERE id = 900001"));
        Assert.Equal("900001", await ScalarAsync(connectionString, "SELECT address_id::text FROM orders WHERE id = 900001"));
        Assert.Equal(
            "shared|IT Park|41.34|Mirzo Ulug'bek 1|3-qavat|Dilshod",
            await ScalarAsync(connectionString, """
                SELECT concat_ws('|', address_snapshot->>'kind', address_snapshot->>'name', address_snapshot->>'lat',
                    address_snapshot->>'address_text', address_snapshot->>'note', address_snapshot->>'contact_name')
                FROM orders WHERE id = 900001
                """));
        Assert.Equal("0", await ScalarAsync(connectionString, "SELECT default_delivery_fee::text FROM cooks WHERE id = 900001"));

        // The id sequence moved with the table: a new address does not collide.
        Assert.NotNull(await ScalarAsync(connectionString, """
            INSERT INTO addresses (cook_id, kind, name, lat, lng, delivery_fee, active)
            VALUES (900001, 'shared', 'Yangi', 41.3, 69.2, 0, true) RETURNING id
            """));
    }

    private async Task<string> CreateDatabaseAsync()
    {
        var name = $"migration_{Guid.NewGuid():N}";
        await ExecuteAsync(fixture.ConnectionString, $"CREATE DATABASE {name}");
        return new NpgsqlConnectionStringBuilder(fixture.ConnectionString) { Database = name }.ConnectionString;
    }

    private static ServiceProvider Services(string connectionString)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Postgres"] = connectionString })
            .Build();
        return new ServiceCollection()
            .AddSingleton<IConfiguration>(configuration)
            .AddInfrastructure()
            .BuildServiceProvider(validateScopes: true);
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
