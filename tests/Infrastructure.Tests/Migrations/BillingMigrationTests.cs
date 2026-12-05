using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Infrastructure.Tests.Migrations;

/// <summary>
/// Step 11 (<c>Billing</c>): invoices keep what their amount was made of (plan, prices, order count; 0 on old rows);
/// a paid invoice has its time and method and an unpaid one has neither; plan names are unique ignoring case; the
/// billing bot texts are seeded in uz and ru. Own database, migrated to the step 10 schema first.
/// </summary>
public sealed class BillingMigrationTests(PostgresFixture fixture)
{
    private const string Before = "20261205110129_Refunds";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static readonly string[] TextKeys =
    [
        "bot.invoice_issued", "bot.invoice.breakdown", "bot.invoice.card", "bot.invoice.no_card", "bot.invoice_reminder",
        "bot.invoice_paid", "bot.invoice_overdue", "bot.trial_ending", "bot.cook_past_due",
        "owner.invoice_overdue", "owner.cook_past_due", "owner.cook_churned", "owner.trial_ended",
        "owner.invoice_undelivered", "owner.cooks_without_plan", "owner.payment_details_missing",
    ];

    [Fact]
    public async Task OldInvoicesSurvive_PaidNeedsTimeAndMethod_PlanNamesUnique_TextsSeeded()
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
            INSERT INTO users (id, first_name, language, telegram_user_id) VALUES (930001, 'Aziza', 'uz', 930001);
            INSERT INTO cooks (id, owner_user_id, display_name, status, work_days, credit_allowed, credit_block, default_delivery_fee)
                VALUES (930001, 930001, 'Aziza oshxonasi', 'active', '{1,2,3,4,5}', true, false, 0);
            INSERT INTO plans (id, name, monthly_price, per_order_price, trial_days, active) VALUES (930001, 'Start', 1, 0, 14, true);
            INSERT INTO invoices (id, cook_id, period_start, period_end, amount, status, due_at)
                VALUES (930001, 930001, '2026-10-01', '2026-11-01', 5, 'pending', '2026-11-08 00:00:00+00');
            """);

        await using (var scope = services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().Database.MigrateAsync(Ct);
        }

        Assert.Equal("5|0|0|0|", await ScalarAsync(connectionString,
            "SELECT amount || '|' || monthly_price || '|' || per_order_price || '|' || order_count || '|' || coalesce(plan_id::text, '') FROM invoices WHERE id = 930001"));

        foreach (var bad in new[]
        {
            "'paid', NULL, NULL", "'paid', now(), NULL", "'paid', NULL, 'cash'", "'pending', now(), 'cash'", "'cancelled', NULL, 'card'",
        })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(connectionString,
                $"INSERT INTO invoices (cook_id, period_start, period_end, amount, due_at, status, paid_at, method) VALUES (930001, '2026-11-01', '2026-12-01', 5, now(), {bad})"));
            Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);
        }

        foreach (var column in new[] { "monthly_price", "per_order_price", "order_count" })
        {
            var negative = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(connectionString,
                $"INSERT INTO invoices (cook_id, period_start, period_end, amount, due_at, status, {column}) VALUES (930001, '2026-11-01', '2026-12-01', 5, now(), 'pending', -1)"));
            Assert.Equal(PostgresErrorCodes.CheckViolation, negative.SqlState);
        }

        await ExecuteAsync(connectionString,
            "INSERT INTO invoices (cook_id, period_start, period_end, amount, due_at, status, paid_at, method) VALUES (930001, '2026-11-01', '2026-12-01', 5, now(), 'paid', now(), 'card')");

        var duplicate = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(connectionString,
            "INSERT INTO plans (name, monthly_price, per_order_price, trial_days, active) VALUES ('START', 1, 0, 14, true)"));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, duplicate.SqlState);
        var blank = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(connectionString,
            "INSERT INTO plans (name, monthly_price, per_order_price, trial_days, active) VALUES ('  ', 1, 0, 14, true)"));
        Assert.Equal(PostgresErrorCodes.CheckViolation, blank.SqlState);

        var keys = string.Join(",", TextKeys.Select(key => $"'{key}'"));
        Assert.Equal((TextKeys.Length * 2).ToString(System.Globalization.CultureInfo.InvariantCulture), await ScalarAsync(connectionString,
            $"SELECT count(*) FROM message_templates WHERE cook_id IS NULL AND lang IN ('uz', 'ru') AND key IN ({keys})"));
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
