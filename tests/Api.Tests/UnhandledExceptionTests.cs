using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Preppa.Api.Tests;

public sealed class UnhandledExceptionTests
{
    private const string Secret = "secret-failure-detail";

    [Fact]
    public async Task UnhandledException_Returns500ProblemDetails_WithoutExceptionDetails()
    {
        await using var factory = new ApiFactory(
            UnreachablePostgres.ConnectionString(),
            configure: builder => builder.ConfigureServices(services =>
                services.AddSingleton<IStartupFilter, ThrowingStartupFilter>()));
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/__throw", TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("\"status\":500", body);
        Assert.DoesNotContain(Secret, body);
        Assert.DoesNotContain("InvalidOperationException", body);
        Assert.True(response.Headers.CacheControl?.NoStore, response.Headers.CacheControl?.ToString());
    }

    private static string Throw() => throw new InvalidOperationException(Secret);

    /// <summary>Maps an anonymous test-only endpoint that throws.</summary>
    private sealed class ThrowingStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            app.UseEndpoints(endpoints => endpoints
                .MapGet("/api/__throw", () => Throw())
                .AllowAnonymous());
        };
    }
}
