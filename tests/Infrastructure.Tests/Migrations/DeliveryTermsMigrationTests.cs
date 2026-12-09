using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Infrastructure.Tests.Migrations;

/// <summary>
/// 19-qadam: every cook gets <c>delivery_terms</c> from the old default fee (never set: fixed, the start step stays open;
/// a deliberate 0: free; above 0: fixed with that fee); the per-address fee and the bonus rules leave the model (the
/// bonus tables stay one release as <c>legacy_*</c>); placed orders keep every amount they had.
/// </summary>
public sealed class DeliveryTermsMigrationTests(PostgresFixture fixture)
{
    private const string Before = "20261209111626_OtherOpenDaysText";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task OldFeesBecomeTerms_OrdersKeepTheirAmounts_BonusTablesBecomeLegacy()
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
            INSERT INTO users (id, first_name, language, telegram_user_id) VALUES
                (920001, 'Aziza', 'uz', 920001), (920002, 'Bek', 'uz', 920002), (920003, 'Dilnoza', 'uz', 920003), (920004, 'Mijoz', 'uz', 920004);
            INSERT INTO cooks (id, owner_user_id, display_name, status, work_days, default_delivery_fee, default_delivery_fee_set_at) VALUES
                (920001, 920001, 'Hech qachon kiritmagan', 'active', '{1,2,3,4,5}', 0, NULL),
                (920002, 920002, 'Bepul', 'active', '{1,2,3,4,5}', 0, '2026-12-01 06:00:00+00'),
                (920003, 920003, 'Qat''iy', 'active', '{1,2,3,4,5}', 8000, '2026-12-02 06:00:00+00');
            INSERT INTO addresses (id, cook_id, kind, name, lat, lng, delivery_fee, active, created_at)
                VALUES (920001, 920003, 'shared', 'IT Park', 41.34, 69.33, 5000, true, now());
            INSERT INTO cook_customers (id, cook_id, user_id, default_address_id, can_message, reminders_enabled)
                VALUES (920001, 920003, 920004, 920001, true, true);
            INSERT INTO daily_menus (id, cook_id, date, deadline_at, status, close_failures)
                VALUES (920001, 920003, '2026-12-01', '2026-12-01 06:00:00+00', 'closed', 0);
            INSERT INTO orders (id, cook_id, menu_id, cook_customer_id, address_id, address_snapshot, created_by, status, subtotal, delivery_fee,
                    discount, total, payment_method, paid_status, client_request_id)
                VALUES (920001, 920003, 920001, 920001, 920001, '{"kind":"shared","name":"IT Park"}', 920004, 'delivered', 30000, 5000, 3000, 32000,
                    'cash', 'unpaid', '00000000-0000-0000-0000-000000092001');
            INSERT INTO bonus_rules (id, cook_id, address_id, type, threshold, value, active)
                VALUES (920001, 920003, 920001, 'discount', 5, '{"percent":10}', true);
            INSERT INTO bonus_applications (id, cook_id, rule_id, menu_id, address_id, order_id, amount)
                VALUES (920001, 920003, 920001, 920001, 920001, 920001, 3000);
            """);

        await using (var scope = services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().Database.MigrateAsync(Ct);
        }

        Assert.Equal(
            "920001:fixed:0:false|920002:free:0:true|920003:fixed:8000:true",
            await ScalarAsync(connectionString, """
                SELECT string_agg(concat(cook_id, ':', mode, ':', fixed_fee, ':', (configured_at IS NOT NULL)::text), '|' ORDER BY cook_id)
                FROM delivery_terms WHERE cook_id BETWEEN 920001 AND 920003
                """));
        Assert.Equal("false", await ScalarAsync(connectionString, "SELECT bool_or(pickup_enabled)::text FROM delivery_terms WHERE cook_id BETWEEN 920001 AND 920003"));
        Assert.Equal(
            "delivery|920001|5000|3000|32000|f|",
            await ScalarAsync(connectionString, "SELECT concat_ws('|', fulfillment, address_id, delivery_fee, discount, total, customer_pays_driver, coalesce(ready_at::text, '')) FROM orders WHERE id = 920001"));
        Assert.Equal("1|1", await ScalarAsync(connectionString,
            "SELECT (SELECT count(*) FROM legacy_bonus_rules WHERE id = 920001) || '|' || (SELECT count(*) FROM legacy_bonus_applications WHERE id = 920001)"));
        Assert.Equal("0", await ScalarAsync(connectionString, """
            SELECT count(*) FROM information_schema.columns
            WHERE (table_name = 'addresses' AND column_name = 'delivery_fee')
               OR (table_name = 'cooks' AND column_name IN ('default_delivery_fee', 'default_delivery_fee_set_at'))
            """));
        Assert.Equal("0", await ScalarAsync(connectionString,
            "SELECT count(*) FROM message_templates WHERE key LIKE 'menu_post.bonus.%' OR key = 'cook.summary.gift'"));
        Assert.Equal("3", await ScalarAsync(connectionString,
            "SELECT count(*) FROM message_templates WHERE key = 'bot.order_ready_pickup' AND cook_id IS NULL"));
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
