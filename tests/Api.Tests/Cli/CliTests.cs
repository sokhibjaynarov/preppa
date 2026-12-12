using Hangfire;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Npgsql;
using Oshpazim.Api.Cli;
using Oshpazim.Api.Deadlines;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Tests.Cli;

/// <summary>
/// SPEC "Qabul mezonlari" → "Production deploy": the one-off deploy commands start no Hangfire server and no hosted
/// service, and connect with a pool of <see cref="Oshpazim.Api.Cli.Cli.PoolSize"/>; the deploy stays under
/// <c>max_connections = 40</c>.
/// </summary>
public sealed class CliTests(ApiPostgresFixture fixture)
{
    private IHost Host(string command) => Oshpazim.Api.Cli.Cli.BuildHost(command, configuration => configuration.AddInMemoryCollection(
        new Dictionary<string, string?>
        {
            ["ConnectionStrings:Postgres"] = fixture.ConnectionString,
            ["Telegram:TokenEncryptionKey"] = TestSettings.TelegramTokenEncryptionKey,
            ["Telegram:PlatformBotToken"] = TestSettings.TelegramPlatformBotToken,
            ["Telegram:WebhookBaseUrl"] = "https://api.example",
        }));

    [Theory]
    [InlineData("migrate")]
    [InlineData("check-webhook")]
    public void Command_HasNoHostedServiceNoHangfire_AndASmallPool(string command)
    {
        using var host = Host(command);
        Assert.Empty(host.Services.GetServices<IHostedService>());
        Assert.Null(host.Services.GetService<JobStorage>());
        Assert.Null(host.Services.GetService<IBackgroundJobClient>());

        var connection = host.Services.GetRequiredService<IOptions<ConnectionStringOptions>>().Value.Postgres;
        Assert.Equal(Oshpazim.Api.Cli.Cli.PoolSize, new NpgsqlConnectionStringBuilder(connection).MaxPoolSize);
        Assert.Equal(2, Oshpazim.Api.Cli.Cli.PoolSize);
    }

    [Fact]
    public async Task Migrate_OnAnUpToDateDatabase_Succeeds()
    {
        using var host = Host(MigrateCommand.Name);
        Assert.Equal(0, await MigrateCommand.RunAsync(host.Services, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void OnlyTheDeployCommands_AreHandled()
    {
        Assert.True(Oshpazim.Api.Cli.Cli.Handles(["migrate"]));
        Assert.True(Oshpazim.Api.Cli.Cli.Handles(["check-webhook", "--wait-seconds", "5"]));
        Assert.False(Oshpazim.Api.Cli.Cli.Handles([]));
        Assert.False(Oshpazim.Api.Cli.Cli.Handles(["--urls", "http://+:8080"]));
        Assert.False(Oshpazim.Api.Cli.Cli.Handles(["check-images"])); // its own branch, before the CLI
    }

    [Fact]
    public void Hangfire_HasItsOwnCappedPool()
    {
        Assert.Equal(8, new JobsOptions().MaxPoolSize);
        var connection = Jobs.HangfireConnectionString("Host=db;Username=u;Password=p;Maximum Pool Size=16", 8);
        Assert.Equal(8, new NpgsqlConnectionStringBuilder(connection).MaxPoolSize);
    }

    [Fact]
    public void ConnectionBudget_StaysUnderPostgresMaxConnections()
    {
        // Production (deploy/docker-compose.prod.yml): the old API runs while a one-off command and its pg_dump run.
        const int api = 16, hangfire = 8, pgDump = 1, superuserReserved = 3, manualPsql = 1;
        Assert.True(api + new JobsOptions().MaxPoolSize + Oshpazim.Api.Cli.Cli.PoolSize + pgDump + superuserReserved + manualPsql <= 40);
        Assert.Equal(hangfire, new JobsOptions().MaxPoolSize);
    }

    // ---- check-webhook verdict ----

    private static readonly DateTimeOffset Since = new(2026, 12, 12, 18, 0, 0, 500, TimeSpan.Zero);

    [Fact]
    public void Webhook_WithThisUrlAndNoError_IsHealthy() =>
        Assert.Null(CheckWebhookCommand.Problem("https://api.example/tg/1", null, null, "https://api.example/tg/1", Since));

    [Fact]
    public void Webhook_WithAnotherUrl_Fails() =>
        Assert.NotNull(CheckWebhookCommand.Problem("https://old.example/tg/1", null, null, "https://api.example/tg/1", Since));

    [Fact]
    public void Webhook_ErrorBeforeTheCheck_DoesNotCount() =>
        Assert.Null(CheckWebhookCommand.Problem(
            "https://api.example/tg/1", Since.AddMinutes(-1), "502 Bad Gateway", "https://api.example/tg/1", Since));

    [Fact]
    public void Webhook_ErrorSinceTheCheck_Fails()
    {
        // Telegram's error time has whole seconds: 18:00:00 is "since" 18:00:00.500.
        var problem = CheckWebhookCommand.Problem(
            "https://api.example/tg/1", new DateTimeOffset(2026, 12, 12, 18, 0, 0, TimeSpan.Zero), "Connection refused", "https://api.example/tg/1", Since);
        Assert.StartsWith("delivery error", problem);
    }
}
