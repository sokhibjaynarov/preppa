using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Preppa.Api.Tests;
using Preppa.Infrastructure.Persistence;
using Preppa.Tests.Shared;

namespace Preppa.Api.Tests;

/// <summary>
/// An API host with a database of its own in the shared container, for tests that look at the whole outbox or at the
/// connection pool: on the shared database every other test's messages and workers would be in the picture. The pool is
/// production's (16 connections). No bot worker runs: a test starts the one it is about. Use as a class fixture.
/// </summary>
public sealed class IsolatedApi(ApiPostgresFixture fixture) : IAsyncLifetime
{
    /// <summary>The API's pool in <c>deploy/prod/docker-compose.yml</c>.</summary>
    public const int PoolSize = 16;

    private ApiFactory? _factory;
    private string? _connectionString;

    public ApiFactory Factory => _factory ?? throw new InvalidOperationException("The fixture is not initialized.");

    public IServiceProvider Services => Factory.Services;

    public FakeTelegramApi Telegram => Factory.Telegram;

    /// <summary>For a second host on the same database: the API after a restart.</summary>
    public string ConnectionString => _connectionString ?? throw new InvalidOperationException("The fixture is not initialized.");

    public async ValueTask InitializeAsync()
    {
        var name = "isolated_" + Guid.NewGuid().ToString("N")[..12];
        await using (var connection = new NpgsqlConnection(fixture.ConnectionString))
        {
            await connection.OpenAsync();
            await using var create = new NpgsqlCommand(
                $"CREATE DATABASE {name} TEMPLATE template0 ENCODING 'UTF8' LOCALE_PROVIDER icu ICU_LOCALE 'und'", connection);
            await create.ExecuteNonQueryAsync();
        }

        _connectionString = new NpgsqlConnectionStringBuilder(fixture.ConnectionString) { Database = name, MaxPoolSize = PoolSize }.ConnectionString;
        _factory = new ApiFactory(_connectionString, new Dictionary<string, string?> { ["Database:ApplyMigrationsOnStartup"] = "true" });
        _ = _factory.Services; // starts the host: the migrations run here
    }

    public async Task<T> WithDbAsync<T>(Func<PreppaDbContext, Task<T>> work)
    {
        await using var scope = Services.CreateAsyncScope();
        return await work(scope.ServiceProvider.GetRequiredService<PreppaDbContext>());
    }

    /// <summary>The host's connections that are inside a transaction now, seen from a connection outside its pool.</summary>
    public async Task<long> OpenTransactionsAsync()
    {
        await using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(_connectionString) { Pooling = false }.ConnectionString);
        await connection.OpenAsync();
        await using var count = new NpgsqlCommand(
            "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND pid <> pg_backend_pid() AND xact_start IS NOT NULL", connection);
        return (long)(await count.ExecuteScalarAsync())!;
    }

    public async ValueTask DisposeAsync()
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }
    }
}
