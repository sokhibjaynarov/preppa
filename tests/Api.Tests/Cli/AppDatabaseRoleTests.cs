using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Hangfire;
using Hangfire.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Preppa.Api.Cli;
using Preppa.Api.Customers;
using Preppa.Api.Deadlines;
using Preppa.Api.Owner;
using Preppa.Api.Tests.Customers;
using Preppa.Api.Tests.Deadlines;
using Preppa.Domain.Menus;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Persistence.Views;
using Preppa.Infrastructure.Reports;

namespace Preppa.Api.Tests.Cli;

/// <summary>
/// Production's API may log in to the database as a restricted role (docs/deploy/DEPLOY.md, "Cheklangan baza roli"):
/// <c>migrate</c>, run by the owner, creates and updates it when <c>Database:AppPassword</c> is set. The API does all
/// its work as that role, and the role can change nothing but rows. Each test has a database of its own.
/// </summary>
[Collection(HangfireGlobalState.Name)]
public sealed class AppDatabaseRoleTests(ApiPostgresFixture fixture)
{
    private const string Password = "0123456789abcdef0123456789abcdef";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheApi_DoesItsWork_AsTheRestrictedRole()
    {
        var owner = await NewDatabaseAsync();
        Assert.Equal(0, await MigrateAsync(owner, Password));

        // Hangfire starts: its tables are there already, the role could not create them. A lock a killed process left goes.
        const string leftover = "hangfire:job of a killed process";
        await ExecuteAsync(owner, $"INSERT INTO hangfire.lock (resource, acquired) VALUES ('{leftover}', now())");
        await using var factory = new ApiFactory(AsApp(owner), new Dictionary<string, string?> { ["Jobs:Enabled"] = "true" });
        var services = factory.Services;
        Assert.Equal(0L, await ScalarAsync(owner, $"SELECT count(*) FROM hangfire.lock WHERE resource = '{leftover}'"));

        // An order through the customer API: rows, sequences, row locks.
        var world = await CustomerApi.SeedWorldAsync(services);
        var customer = await CustomerApi.CustomerAsync(services, world);
        using var asCustomer = Client(factory, customer.Token);
        using var placed = await CustomerApi.PlaceAsync(asCustomer, world.MenuId, CustomerApi.OrderBody(lines: (world.PlovItemId, 2)));
        var order = (await CustomerApi.ReadAsync<CustomerPlacedOrderResponse>(services, placed)).Order;

        // CloseDeadlines in the Hangfire server.
        await DeadlineWorld.PassDeadlineAsync(services, world.MenuId);
        await RunJobAsync(services, CloseDeadlinesJob.Id);
        Assert.Equal(MenuStatus.Closed, await DeadlineWorld.WithDbAsync(services, db =>
            db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name]).Where(menu => menu.Id == world.MenuId).Select(menu => menu.Status).SingleAsync(Ct)));

        using var asCook = Client(factory, CustomerApi.CookToken(services, world.Cook));
        using var paid = await asCook.PostAsJsonAsync($"/api/cook/orders/{order.Id}/payment", new { method = "cash" }, Ct);
        Assert.Equal(HttpStatusCode.OK, paid.StatusCode);

        // The stats view, by its job and by the report: refreshing it takes more than reading and writing rows.
        await RunJobAsync(services, RefreshStatsViewJob.Id);
        var report = await CustomerApi.GetAsync<CookReport>(services, asCook, "/api/cook/reports");
        Assert.Equal((1L, order.Total, order.Total), (report.Selected.Orders, report.Selected.Sales, report.Selected.Received));
    }

    [Fact]
    public async Task TheRole_CannotReachBeyondTheRows()
    {
        var owner = await NewDatabaseAsync();
        Assert.Equal(0, await MigrateAsync(owner, Password));

        string[] refused =
        [
            "CREATE ROLE intruder LOGIN SUPERUSER",
            "ALTER ROLE preppa_app SUPERUSER",
            "CREATE DATABASE elsewhere",
            "CREATE SCHEMA notes",
            "CREATE TABLE notes (id int)",
            "CREATE TABLE hangfire.notes (id int)",
            "ALTER TABLE orders ADD COLUMN note text",
            "TRUNCATE ledger_entries",
            "DROP TABLE orders",
            "DROP MATERIALIZED VIEW v_cook_daily_stats",
            "DELETE FROM \"__EFMigrationsHistory\"",
            "COPY (SELECT 1) TO PROGRAM 'cat'",
            "COPY users (first_name) FROM PROGRAM 'id'",
            "COPY users TO '/tmp/users.csv'",
            "SELECT pg_read_file('/etc/passwd')",
            "SELECT rolpassword FROM pg_authid",
        ];
        await Assert.AllAsync(refused, async sql =>
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(AsApp(owner), sql));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
        });
    }

    [Fact]
    public async Task ALaterMigration_ReachesTheRole()
    {
        var owner = await NewDatabaseAsync();
        Assert.Equal(0, await MigrateAsync(owner, Password));

        // What a new table brings is the role's at once: the running release may write to it.
        await ExecuteAsync(owner, "CREATE TABLE later (id bigserial PRIMARY KEY, note text)");
        await ExecuteAsync(AsApp(owner), "INSERT INTO later (note) VALUES ('new')");

        // A migration that changes a column of the stats view creates the view again; the next `migrate` hands it over.
        await ExecuteAsync(owner, """
            DO $$ DECLARE body text := pg_get_viewdef('v_cook_daily_stats'); BEGIN
              DROP MATERIALIZED VIEW v_cook_daily_stats;
              EXECUTE 'CREATE MATERIALIZED VIEW v_cook_daily_stats AS ' || body;
              CREATE UNIQUE INDEX ON v_cook_daily_stats (cook_id, date);
            END $$
            """);
        await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(AsApp(owner), CookDailyStatsView.RefreshSql));
        Assert.Equal(0, await MigrateAsync(owner, Password));
        await ExecuteAsync(AsApp(owner), CookDailyStatsView.RefreshSql);
    }

    [Fact]
    public async Task ANewPassword_ReplacesTheOldOne()
    {
        const string next = "fedcba9876543210fedcba9876543210";
        var owner = await NewDatabaseAsync();
        Assert.Equal(0, await MigrateAsync(owner, Password));
        await ExecuteAsync(AsApp(owner), "SELECT 1");

        Assert.Equal(0, await MigrateAsync(owner, next));
        await ExecuteAsync(AsApp(owner, next), "SELECT 1");
        var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(AsApp(owner), "SELECT 1"));
        Assert.Equal(PostgresErrorCodes.InvalidPassword, refused.SqlState);
    }

    [Fact]
    public async Task WithoutAPassword_MigrateGrantsNothing()
    {
        var owner = await NewDatabaseAsync();
        Assert.Equal(0, await MigrateAsync(owner, ""));
        Assert.Equal(0L, await ScalarAsync(owner, "SELECT count(*) FROM pg_default_acl"));
        Assert.Equal(0L, await ScalarAsync(owner, "SELECT count(*) FROM pg_namespace WHERE nspname = 'hangfire'"));
    }

    [Theory]
    [InlineData("short")]
    [InlineData("0123456789abcdef;Username=preppa")]
    [InlineData("0123456789abcdef'0123456789abcde")]
    public async Task APasswordThatWouldNotSurviveTheConnectionString_StopsTheDeploy_BeforeAnyChange(string password)
    {
        var owner = await NewDatabaseAsync();
        Assert.Equal(1, await MigrateAsync(owner, password));
        Assert.Equal(0L, await ScalarAsync(owner, "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'public'"));
    }

    private async Task<string> NewDatabaseAsync()
    {
        var name = $"role_{Guid.NewGuid():N}";
        await ExecuteAsync(fixture.ConnectionString, $"CREATE DATABASE {name}");
        return new NpgsqlConnectionStringBuilder(fixture.ConnectionString) { Database = name, Pooling = false }.ConnectionString;
    }

    private static string AsApp(string owner, string password = Password) =>
        new NpgsqlConnectionStringBuilder(owner) { Username = AppDatabaseRole.Name, Password = password }.ConnectionString;

    private static async Task<int> MigrateAsync(string owner, string appPassword)
    {
        using var host = Preppa.Api.Cli.Cli.BuildHost(MigrateCommand.Name, configuration => configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:Postgres"] = owner,
                ["Database:AppPassword"] = appPassword,
                ["Telegram:TokenEncryptionKey"] = TestSettings.TelegramTokenEncryptionKey,
                ["Telegram:PlatformBotToken"] = TestSettings.TelegramPlatformBotToken,
            }));
        return await MigrateCommand.RunAsync(host.Services, Ct);
    }

    private static HttpClient Client(ApiFactory factory, string token)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    /// <summary>Triggers a recurring job and waits until the Hangfire server has run it.</summary>
    private static async Task RunJobAsync(IServiceProvider services, string id)
    {
        var storage = services.GetRequiredService<JobStorage>();
        var jobId = services.GetRequiredService<IRecurringJobManagerV2>().TriggerJob(id);
        for (var attempt = 0; attempt < 150; attempt++)
        {
            using var connection = storage.GetConnection();
            var state = connection.GetStateData(jobId);
            if (state?.Name == "Succeeded")
            {
                return;
            }

            Assert.False(state?.Name == "Failed", $"{id}: {state?.Reason} {string.Join(' ', state?.Data?.Values ?? [])}");
            await Task.Delay(200, Ct);
        }

        Assert.Fail($"{id} did not run");
    }

    private static async Task ExecuteAsync(string connectionString, string sql) => await ScalarAsync(connectionString, sql);

    private static async Task<object?> ScalarAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync(Ct);
    }
}
