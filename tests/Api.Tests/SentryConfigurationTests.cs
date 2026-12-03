using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Sentry.AspNetCore;

namespace Oshpazim.Api.Tests;

public sealed class SentryConfigurationTests
{
    [Fact]
    public async Task Sentry_TakesDsnFromConfiguration_AndSendsNoPersonalData()
    {
        const string dsn = "https://public@o0.ingest.sentry.io/1";
        await using var factory = new ApiFactory(UnreachablePostgres.ConnectionString());
        await using var configured = factory.WithWebHostBuilder(builder => builder.UseSetting("Sentry:Dsn", dsn));

        var options = configured.Services.GetRequiredService<IOptions<SentryAspNetCoreOptions>>().Value;

        Assert.Equal(dsn, options.Dsn);

        // Names and phones stay on the server in Uzbekistan (SPEC "Arxitektura").
        Assert.False(options.SendDefaultPii);
    }
}
