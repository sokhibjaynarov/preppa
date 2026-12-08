using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Infrastructure.Tests.Migrations;

/// <summary>
/// Step 10 (<c>DebtLedger</c>): the step 7 "one payment entry per order" index becomes one per (payment, order), so a
/// partial payment can put a second entry on an order; existing entries survive; payments get a client_request_id;
/// cooks get <c>debt_reminders_enabled</c> (off); the new bot texts are seeded in uz and ru. Own database, migrated to
/// the step 9 schema first. The later <c>Refunds</c> migration (no customer credit) adds the <c>refund</c> ledger type.
/// </summary>
public sealed class DebtLedgerMigrationTests(PostgresFixture fixture)
{
    private const string Before = "20261205085026_DeliveryFeeSetAt";

    private const string BeforeRemoveCredit = "20261207115855_SetTexts";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ExistingEntriesSurvive_ASecondPartialEntryFits_ADuplicateDoesNot()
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
            INSERT INTO users (id, first_name, language, telegram_user_id) VALUES (920001, 'Aziza', 'uz', 920001), (920002, 'Bek', 'uz', 920002);
            INSERT INTO cooks (id, owner_user_id, display_name, status, work_days, credit_allowed, credit_block, default_delivery_fee)
                VALUES (920001, 920001, 'Aziza oshxonasi', 'active', '{1,2,3,4,5}', true, false, 0);
            INSERT INTO addresses (id, cook_id, kind, name, lat, lng, delivery_fee, active)
                VALUES (920001, 920001, 'shared', 'IT Park', 41.3, 69.2, 0, true);
            INSERT INTO cook_customers (id, cook_id, user_id, can_message, reminders_enabled)
                VALUES (920001, 920001, 920002, true, true);
            INSERT INTO daily_menus (id, cook_id, date, deadline_at, status, close_failures)
                VALUES (920001, 920001, '2026-12-01', '2026-12-01 06:00:00+00', 'closed', 0);
            INSERT INTO orders (id, cook_id, menu_id, cook_customer_id, address_id, address_snapshot, created_by, status, subtotal,
                    delivery_fee, discount, total, payment_method, paid_status, client_request_id)
                VALUES (920001, 920001, 920001, 920001, 920001, '{"name":"IT Park"}', 920002, 'preparing', 30000, 0, 0, 30000,
                    'credit', 'paid', '00000000-0000-0000-0000-000000000921');
            INSERT INTO payments (id, cook_id, cook_customer_id, amount, method, status, created_by)
                VALUES (920001, 920001, 920001, 30000, 'cash', 'confirmed', 920001), (920002, 920001, 920001, 1000, 'cash', 'confirmed', 920001);
            INSERT INTO ledger_entries (cook_id, cook_customer_id, type, amount, order_id, payment_id)
                VALUES (920001, 920001, 'order_charge', -30000, 920001, NULL), (920001, 920001, 'payment', 30000, 920001, 920001);
            """);

        await using (var scope = services.CreateAsyncScope())
        {
            // Up to the last migration that still had the credit columns (RemoveCredit drops them).
            await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().GetService<IMigrator>().MigrateAsync(BeforeRemoveCredit, Ct);
        }

        Assert.Equal("0", await ScalarAsync(connectionString, "SELECT sum(amount) FROM ledger_entries WHERE cook_customer_id = 920001"));
        Assert.Equal("false", await ScalarAsync(connectionString, "SELECT debt_reminders_enabled::text FROM cooks WHERE id = 920001"));
        Assert.Equal("", await ScalarAsync(connectionString, "SELECT coalesce(client_request_id::text, '') FROM payments WHERE id = 920001"));

        // A second payment on the same order (a partial payment): allowed now.
        await ExecuteAsync(connectionString,
            "INSERT INTO ledger_entries (cook_id, cook_customer_id, type, amount, order_id, payment_id) VALUES (920001, 920001, 'payment', 1000, 920001, 920002)");

        // The same payment on the same order twice: still refused.
        var duplicate = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(connectionString,
            "INSERT INTO ledger_entries (cook_id, cook_customer_id, type, amount, order_id, payment_id) VALUES (920001, 920001, 'payment', 1000, 920001, 920002)"));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, duplicate.SqlState);

        // client_request_id is unique per cook.
        await ExecuteAsync(connectionString,
            "INSERT INTO payments (cook_id, cook_customer_id, amount, method, status, client_request_id) VALUES (920001, 920001, 5, 'cash', 'confirmed', '00000000-0000-0000-0000-00000000aaaa')");
        var repeated = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(connectionString,
            "INSERT INTO payments (cook_id, cook_customer_id, amount, method, status, client_request_id) VALUES (920001, 920001, 5, 'cash', 'confirmed', '00000000-0000-0000-0000-00000000aaaa')"));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, repeated.SqlState);

        // A notice goes once per (customer, kind, key).
        await ExecuteAsync(connectionString,
            "INSERT INTO debt_notices (cook_id, cook_customer_id, kind, notice_key) VALUES (920001, 920001, 'weekly', '2026-11-30')");
        var notice = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(connectionString,
            "INSERT INTO debt_notices (cook_id, cook_customer_id, kind, notice_key) VALUES (920001, 920001, 'weekly', '2026-11-30')"));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, notice.SqlState);

        Assert.Equal("6", await ScalarAsync(connectionString,
            "SELECT count(*) FROM message_templates WHERE cook_id IS NULL AND lang IN ('uz', 'ru') AND key IN ('bot.debt_reminder', 'bot.debt_statement', 'bot.order_edited_after_close')"));

        // Refunds (migration Refunds, no customer credit): negative and on an order, or refused.
        await ExecuteAsync(connectionString,
            "INSERT INTO ledger_entries (cook_id, cook_customer_id, type, amount, order_id) VALUES (920001, 920001, 'refund', -1000, 920001)");
        foreach (var bad in new[] { "1000, 920001", "-1000, NULL" })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(connectionString,
                $"INSERT INTO ledger_entries (cook_id, cook_customer_id, type, amount, order_id) VALUES (920001, 920001, 'refund', {bad})"));
            Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);
        }

        Assert.Equal("2", await ScalarAsync(connectionString,
            "SELECT count(*) FROM message_templates WHERE cook_id IS NULL AND lang IN ('uz', 'ru') AND key = 'bot.order_refunded'"));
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
