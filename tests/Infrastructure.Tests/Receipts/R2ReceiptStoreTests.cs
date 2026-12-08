using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Amazon.S3;
using Microsoft.Extensions.Logging;
using Oshpazim.Infrastructure.Images;
using Oshpazim.Infrastructure.Receipts;

namespace Oshpazim.Infrastructure.Tests.Receipts;

/// <summary>
/// The receipts store talks S3 to its own private bucket (not the public photos bucket) and never marks an object
/// cacheable. No real R2: a local listener records the requests. A real-R2 check is a manual step (HANDOFF).
/// </summary>
public sealed class R2ReceiptStoreTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Put_GoesToTheReceiptsBucket_PrivateAndOpaque()
    {
        using var endpoint = new RecordingEndpoint(200);
        using var store = StoreFor(endpoint.Url);

        await store.PutAsync("7/abc", [1, 2, 3], Ct);

        var request = Assert.Single(endpoint.Requests);
        Assert.Equal("PUT", request.Method);
        Assert.Equal("/oshpazim-receipts/7/abc", request.Path);
        Assert.Equal("private, no-store", request.CacheControl);
        Assert.Equal("application/octet-stream", request.ContentType);
    }

    [Fact]
    public async Task Get_Missing_IsNull_AndFailure_IsUnavailable()
    {
        using (var missing = new RecordingEndpoint(404))
        using (var store = StoreFor(missing.Url))
        {
            Assert.Null(await store.GetAsync("7/abc", Ct));
            Assert.Equal("/oshpazim-receipts/7/abc", Assert.Single(missing.Requests).Path);
        }

        using var failing = new RecordingEndpoint(500);
        using var broken = StoreFor(failing.Url);
        await Assert.ThrowsAsync<ImageStoreUnavailableException>(() => broken.GetAsync("7/abc", Ct));
    }

    [Fact]
    public async Task Delete_GoesToTheReceiptsBucket()
    {
        using var endpoint = new RecordingEndpoint(204);
        using var store = StoreFor(endpoint.Url);

        await store.DeleteAsync("7/abc", Ct);

        var request = Assert.Single(endpoint.Requests);
        Assert.Equal(("DELETE", "/oshpazim-receipts/7/abc"), (request.Method, request.Path));
    }

    /// <summary>
    /// Today's real failure: a token without the receipts bucket answers 403 AccessDenied. The log tells which store and
    /// which operation failed, and the S3 code, so it is not mistaken for the photos bucket; never the bucket or the key.
    /// </summary>
    [Fact]
    public async Task Forbidden_IsUnavailable_AndTheLogNamesTheStoreOperationAndCode()
    {
        const string AccessDenied = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Error><Code>AccessDenied</Code><Message>Access Denied</Message></Error>";
        using var endpoint = new RecordingEndpoint(403, AccessDenied);
        var log = new ListLogger();
        using var store = StoreFor(endpoint.Url, log);

        await Assert.ThrowsAsync<ImageStoreUnavailableException>(() => store.PutAsync("7/secret-key", [1, 2, 3], Ct));

        var line = Assert.Single(log.Lines);
        Assert.Contains("receipts", line, StringComparison.Ordinal);
        Assert.Contains("Put", line, StringComparison.Ordinal);
        Assert.Contains("Forbidden", line, StringComparison.Ordinal);
        Assert.Contains("AccessDenied", line, StringComparison.Ordinal);
        Assert.DoesNotContain("oshpazim-receipts", line, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-key", line, StringComparison.Ordinal);
    }

    /// <summary>The customer waits on a phone behind Cloudflare's 100 s limit: 20 s per attempt, one retry.</summary>
    [Fact]
    public void ProductionConfig_FailsWellUnderCloudflaresLimit()
    {
        Assert.Equal(TimeSpan.FromSeconds(20), R2ReceiptStore.Timeout);
        Assert.Equal(1, R2ReceiptStore.MaxErrorRetry);
        Assert.True(R2ReceiptStore.Timeout * (R2ReceiptStore.MaxErrorRetry + 1) < TimeSpan.FromSeconds(60));
    }

    private static R2ReceiptStore StoreFor(string url, ILogger<R2ImageStore>? logger = null) =>
        new(
            new R2Options { AccessKeyId = "test", SecretAccessKey = "test", Bucket = "oshpazim-photos" },
            "oshpazim-receipts",
            new AmazonS3Config { ServiceURL = url, AuthenticationRegion = "auto", ForcePathStyle = true, MaxErrorRetry = 0, Timeout = TimeSpan.FromSeconds(10) },
            disablePayloadSigning: false,
            logger);

    private sealed class ListLogger : ILogger<R2ImageStore>
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Enqueue(formatter(state, exception));
    }

    private sealed record Recorded(string Method, string Path, string? CacheControl, string? ContentType);

    private sealed class RecordingEndpoint : IDisposable
    {
        private readonly HttpListener _listener = new();

        public RecordingEndpoint(int status, string? body = null)
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            Url = $"http://127.0.0.1:{port}";
            _listener.Prefixes.Add($"{Url}/");
            _listener.Start();
            _ = Task.Run(async () =>
            {
                while (_listener.IsListening)
                {
                    HttpListenerContext context;
                    try
                    {
                        context = await _listener.GetContextAsync();
                    }
                    catch (Exception)
                    {
                        return;
                    }

                    var request = context.Request;
                    using (var drain = new MemoryStream())
                    {
                        await request.InputStream.CopyToAsync(drain);
                    }

                    Requests.Enqueue(new Recorded(request.HttpMethod, request.Url!.AbsolutePath, request.Headers["Cache-Control"], request.ContentType));
                    context.Response.StatusCode = status;
                    if (body is not null)
                    {
                        context.Response.ContentType = "application/xml";
                        var bytes = System.Text.Encoding.UTF8.GetBytes(body);
                        await context.Response.OutputStream.WriteAsync(bytes);
                    }

                    context.Response.Close();
                }
            });
        }

        public string Url { get; }

        public ConcurrentQueue<Recorded> Requests { get; } = new();

        public void Dispose() => _listener.Close();
    }
}
