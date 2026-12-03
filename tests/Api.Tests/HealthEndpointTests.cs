using System.Net;
using Microsoft.Extensions.Options;

namespace Oshpazim.Api.Tests;

public sealed class HealthEndpointTests
{
    [Fact]
    public async Task Health_ReturnsHealthy_EvenWhenPostgresIsUnreachable()
    {
        await using var factory = new ApiFactory(UnreachablePostgres.ConnectionString());
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/health", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Ready_Returns503_WhenPostgresIsUnreachable()
    {
        await using var factory = new ApiFactory(UnreachablePostgres.ConnectionString());
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/health/ready", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("Unhealthy", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Startup_Fails_WhenPostgresConnectionStringIsMissing()
    {
        await using var factory = new ApiFactory(postgresConnectionString: string.Empty);

        var exception = Assert.Throws<OptionsValidationException>(() => factory.CreateClient());

        Assert.Contains("ConnectionStrings:Postgres is required.", exception.Failures);
    }
}
