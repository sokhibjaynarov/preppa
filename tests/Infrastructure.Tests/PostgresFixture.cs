using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Infrastructure;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Tests;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(PostgresFixture))]

namespace Preppa.Infrastructure.Tests;

/// <summary>
/// One PostgreSQL container per test run, migrated through the production DI registration.
/// Tests share the database; each test creates its own cooks, so tests never see each other's rows
/// through a tenant-scoped context (which is exactly the property under test).
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    // Same image and ICU collation as deploy/docker-compose.yml.
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:18.7-trixie")
        .WithEnvironment("POSTGRES_INITDB_ARGS", "--encoding=UTF8 --locale-provider=icu --icu-locale=und")
        .Build();

    private ServiceProvider? _services;

    // AddDbContext options keep the resolving scope as EF's application service provider,
    // so that scope lives as long as the fixture.
    private AsyncServiceScope? _optionsScope;
    private DbContextOptions<PreppaDbContext>? _options;

    public string ConnectionString => _container.GetConnectionString();

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Postgres"] = ConnectionString })
            .Build();

        _services = new ServiceCollection()
            .AddSingleton<IConfiguration>(configuration)
            .AddInfrastructure()
            .BuildServiceProvider(validateScopes: true);

        await _services.ApplyMigrationsAsync(CancellationToken.None);

        _optionsScope = _services.CreateAsyncScope();
        _options = _optionsScope.Value.ServiceProvider.GetRequiredService<DbContextOptions<PreppaDbContext>>();
    }

    /// <summary>
    /// A context acting as cook <paramref name="cookId"/> (the cook's panel), or a platform context
    /// with no tenant when it is null.
    /// </summary>
    public PreppaDbContext CreateContext(long? cookId)
    {
        var tenant = new CookTenant();
        if (cookId is long id)
        {
            tenant.SetCook(id);
        }

        return CreateContext(tenant);
    }

    /// <summary>A context acting as customer <paramref name="userId"/> in cook <paramref name="cookId"/>'s Mini App.</summary>
    public PreppaDbContext CreateCustomerContext(long cookId, long userId)
    {
        var tenant = new CookTenant();
        tenant.SetCustomer(cookId, userId);
        return CreateContext(tenant);
    }

    /// <summary>A context of somebody on cook <paramref name="cookId"/>'s public site.</summary>
    public PreppaDbContext CreateVisitorContext(long cookId)
    {
        var tenant = new CookTenant();
        tenant.SetVisitor(cookId);
        return CreateContext(tenant);
    }

    /// <summary>A cook context with EF interceptors (fault injection: a write that fails half-way).</summary>
    public PreppaDbContext CreateContext(long cookId, params Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor[] interceptors)
    {
        var tenant = new CookTenant();
        tenant.SetCook(cookId);
        var options = new DbContextOptionsBuilder<PreppaDbContext>(
                _options ?? throw new InvalidOperationException("The fixture is not initialized."))
            .AddInterceptors(interceptors)
            .Options;
        return new(options, tenant);
    }

    /// <summary>A context over the given tenant holder (a job sets the tenant itself).</summary>
    public PreppaDbContext CreateContext(CookTenant tenant) =>
        new(_options ?? throw new InvalidOperationException("The fixture is not initialized."), tenant);

    public async ValueTask DisposeAsync()
    {
        if (_optionsScope is { } optionsScope)
        {
            await optionsScope.DisposeAsync();
        }

        if (_services is not null)
        {
            await _services.DisposeAsync();
        }

        await _container.DisposeAsync();
    }
}
