using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Infrastructure.Persistence;

/// <summary>Used only by <c>dotnet ef</c>. Adding a migration does not connect to the database.</summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<PreppaDbContext>
{
    // The local development database from deploy/.env.example and appsettings.Development.json.
    private const string DevelopmentConnectionString =
        "Host=localhost;Port=5433;Database=preppa;Username=preppa;Password=preppa_dev";

    public PreppaDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Postgres")
            ?? DevelopmentConnectionString;

        var options = new DbContextOptionsBuilder<PreppaDbContext>()
            .UseNpgsql(connectionString)
            .UseSnakeCaseNamingConvention()
            .Options;

        return new PreppaDbContext(options, new CookTenant());
    }
}
