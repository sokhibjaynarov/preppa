using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Sentry;
using Sentry.AspNetCore;
using Sentry.Extensibility;
using Sentry.Protocol.Envelopes;

namespace Preppa.Api.Tests.Http;

/// <summary>The Sentry SDK keeps its hub in a process-wide static, set by whichever host starts last: never in parallel.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SentryGlobalState
{
    public const string Name = "Sentry global state";
}

/// <summary>
/// An error report to Sentry says what failed, never for whom: Sentry's servers are abroad, and personal data stays on
/// the server in Uzbekistan (SPEC "Arxitektura"). The report is read as it would leave the process.
/// </summary>
[Collection(SentryGlobalState.Name)]
public sealed class SentryPrivacyTests
{
    private const string Failure = "test-only failure for the error report";
    private const string Visitor = "203.0.113.77";
    private const string VisitorIpv6 = "2001:db8:77::9";
    private const string CourierToken = "courier-token-of-this-test";
    private const string BearerToken = "bearer-token-of-this-test";
    private const string Phone = "901234567";

    [Fact]
    public async Task AnErrorReport_HasNoVisitorAddress_NoToken_AndNoSearchText()
    {
        var ct = TestContext.Current.CancellationToken;
        var sentry = new RecordingTransport();
        await using var factory = Host(sentry);
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/__throw?search={Phone}");
        request.Headers.Add("X-Forwarded-For", $"{VisitorIpv6}, {Visitor}");
        request.Headers.Add("CF-Connecting-IP", Visitor);
        request.Headers.Add("X-Real-IP", Visitor);
        request.Headers.Add("Forwarded", $"for={Visitor}");
        request.Headers.Add("X-Courier-Token", CourierToken);
        request.Headers.Add("Authorization", $"Bearer {BearerToken}");
        request.Headers.Add("Cookie", $"session={BearerToken}");
        request.Headers.Add("Referer", $"https://app.preppa.test/c/{CourierToken}");
        request.Headers.Add("User-Agent", "TestBrowser/1.0");

        using var response = await client.SendAsync(request, ct);
        await SentrySdk.FlushAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var report = Assert.Single(sentry.Sent, envelope => envelope.Contains(Failure, StringComparison.Ordinal));
        Assert.Contains("/api/__throw", report, StringComparison.Ordinal);
        Assert.Contains("TestBrowser/1.0", report, StringComparison.Ordinal);
        Assert.All(
            [Visitor, VisitorIpv6, CourierToken, BearerToken, Phone],
            personal => Assert.DoesNotContain(personal, report, StringComparison.Ordinal));
    }

    /// <summary>A screen that did not open on somebody's phone is a report too, as clean as its line in the log.</summary>
    [Fact]
    public async Task AnErrorOfABrowser_IsReported_Cleaned()
    {
        var ct = TestContext.Current.CancellationToken;
        var sentry = new RecordingTransport();
        await using var factory = Host(sentry);
        using var client = factory.CreateClient();
        using var content = new StringContent(
            $$"""{"app":"miniapp","kind":"render","message":"TypeError: {{Failure}} +998{{Phone}}","stack":"at https://app.preppa.test/c/{{CourierToken}}:1:22"}""",
            Encoding.UTF8,
            "application/json");

        using var response = await client.PostAsync("/api/client-errors", content, ct);
        await SentrySdk.FlushAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        // Told by its template: the host has no database, so the alert to the owners fails, and that is reported too.
        var report = Assert.Single(sentry.Sent, envelope => envelope.Contains("Client error in {App}", StringComparison.Ordinal));
        Assert.Contains($"Client error in miniapp (render) at unknown route: TypeError: {Failure} # | at /c/:token:1:22", report, StringComparison.Ordinal);
        Assert.All([CourierToken, Phone], personal => Assert.DoesNotContain(personal, report, StringComparison.Ordinal));
    }

    private static ApiFactory Host(RecordingTransport sentry) => new(
        UnreachablePostgres.ConnectionString(),
        new Dictionary<string, string?> { ["Sentry:Dsn"] = "https://public@sentry.preppa.test/1" },
        builder => builder.ConfigureServices(services =>
        {
            services.Configure<SentryAspNetCoreOptions>(options => options.Transport = sentry);
            services.AddSingleton<IStartupFilter, ThrowingStartupFilter>();
            // ApiFactory clears every logger; in production the SDK's own one reports error lines and keeps the others as breadcrumbs.
            services.AddSingleton(provider => (ILoggerProvider)ActivatorUtilities.CreateInstance(
                provider, typeof(SentryAspNetCoreOptions).Assembly.GetType("Sentry.AspNetCore.SentryAspNetCoreLoggerProvider", throwOnError: true)!));
        }));

    private static string Throw() => throw new InvalidOperationException(Failure);

    /// <summary>Maps an anonymous test-only endpoint that throws.</summary>
    private sealed class ThrowingStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            app.UseEndpoints(endpoints => endpoints.MapGet("/api/__throw", () => Throw()).AllowAnonymous());
        };
    }

    /// <summary>Keeps every envelope the SDK would send, as text.</summary>
    private sealed class RecordingTransport : ITransport
    {
        public ConcurrentBag<string> Sent { get; } = [];

        public async Task SendEnvelopeAsync(Envelope envelope, CancellationToken cancellationToken = default)
        {
            using var content = new MemoryStream();
            await envelope.SerializeAsync(content, null, cancellationToken);
            Sent.Add(Encoding.UTF8.GetString(content.ToArray()));
        }
    }
}
