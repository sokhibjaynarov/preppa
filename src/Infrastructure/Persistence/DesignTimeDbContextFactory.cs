using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Infrastructure.Persistence;

/// <summary>Used only by <c>dotnet ef</c>. Adding a migration does not connect to the database.</summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<OshpazimDbContext>
{
    // The local development database from deploy/.env.example and appsettings.Development.json.
    private const string DevelopmentConnectionString =
        "Host=localhost;Port=5433;Database=oshpazim;Username=oshpazim;Password=oshpazim_dev";

    public OshpazimDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Postgres")
            ?? DevelopmentConnectionString;

        var options = new DbContextOptionsBuilder<OshpazimDbContext>()
            .UseNpgsql(connectionString)
            .UseSnakeCaseNamingConvention()
            .Options;

        return new OshpazimDbContext(options, new CookTenant());
    }
}
