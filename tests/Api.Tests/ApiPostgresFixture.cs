using System.Net.Http.Headers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using Oshpazim.Api.Tests;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(ApiPostgresFixture))]

namespace Oshpazim.Api.Tests;

/// <summary>
/// One PostgreSQL container and one API host per test run. The host applies the migrations on startup,
/// as deploys do. Tests share the database, so each test seeds its own rows.
/// </summary>
public sealed class ApiPostgresFixture : IAsyncLifetime
{
    // Same image and ICU collation as deploy/docker-compose.yml.
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:18.7-trixie")
        .WithEnvironment("POSTGRES_INITDB_ARGS", "--encoding=UTF8 --locale-provider=icu --icu-locale=und")
        .Build();

    private ApiFactory? _factory;

    public string ConnectionString => _container.GetConnectionString();

    /// <summary>Every log entry of the shared host, at Trace: what the secret leak checks read.</summary>
    public CapturingLoggerProvider Logs { get; } = new();

    public ApiFactory Factory => _factory ?? throw new InvalidOperationException("The fixture is not initialized.");

    public IServiceProvider Services => Factory.Services;

    /// <summary>The shared host's menu post update interval: short, so tests need not wait the production 30 s.</summary>
    public TimeSpan UpdateInterval { get; } = TimeSpan.FromSeconds(1);

    /// <summary>A client for the shared host, sending <paramref name="token"/> as a bearer token when given.</summary>
    public HttpClient CreateClient(string? token = null)
    {
        var client = Factory.CreateClient();
        if (token is not null)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return client;
    }

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();

        _factory = new ApiFactory(
            ConnectionString,
            new Dictionary<string, string?>
            {
                ["Database:ApplyMigrationsOnStartup"] = "true",
                ["MenuPosts:UpdateInterval"] = UpdateInterval.ToString("c", System.Globalization.CultureInfo.InvariantCulture),
            },
            builder => builder.ConfigureLogging(logging =>
            {
                logging.SetMinimumLevel(LogLevel.Trace);
                logging.AddProvider(Logs);

                // A provider-specific rule beats the provider-agnostic ones in appsettings.json (Default=Information).
                logging.AddFilter<CapturingLoggerProvider>(null, LogLevel.Trace);
            }),
            botWorkers: true);

        // Starts the host now, so the migrations run once here instead of inside the first test.
        _ = _factory.Services;
    }

    public async ValueTask DisposeAsync()
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        await _container.DisposeAsync();
    }
}
