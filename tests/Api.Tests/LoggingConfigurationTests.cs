using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Preppa.Api.Tests;

/// <summary>
/// EF Core logs every SQL command at Information. Production (and every non-Development host) keeps them out of the
/// log: the polling workers (outbox, menu posts) filled the server's container log with SQL. Development still shows them.
/// </summary>
public sealed class LoggingConfigurationTests
{
    private const string SqlCommands = "Microsoft.EntityFrameworkCore.Database.Command";

    [Theory]
    [InlineData("Production", false)]
    [InlineData("Testing", false)]
    [InlineData("Development", true)]
    public void SqlCommandLog_IsOnOnlyInDevelopment(string environment, bool sqlLogged)
    {
        // The same files, in the same order, that WebApplication.CreateBuilder reads.
        var configuration = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: false)
            .AddJsonFile($"appsettings.{environment}.json", optional: true)
            .Build();
        using var services = new ServiceCollection()
            .AddLogging(logging =>
            {
                logging.AddConfiguration(configuration.GetSection("Logging"));
                logging.AddProvider(new CapturingLoggerProvider());
            })
            .BuildServiceProvider();
        var loggers = services.GetRequiredService<ILoggerFactory>();

        var sql = loggers.CreateLogger(SqlCommands);
        Assert.Equal(sqlLogged, sql.IsEnabled(LogLevel.Information));
        Assert.True(sql.IsEnabled(LogLevel.Warning));

        // Only the SQL command category moves: the app's own Information logs and EF's other categories stay.
        Assert.True(loggers.CreateLogger("Preppa.Api").IsEnabled(LogLevel.Information));
        Assert.True(loggers.CreateLogger("Microsoft.EntityFrameworkCore.Migrations").IsEnabled(LogLevel.Information));
    }
}
