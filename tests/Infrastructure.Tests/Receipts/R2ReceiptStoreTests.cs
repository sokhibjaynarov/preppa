using System.Collections.Concurrent;
using Amazon.S3;
using Microsoft.Extensions.Logging;
using Preppa.Infrastructure.Images;
using Preppa.Infrastructure.Receipts;

namespace Preppa.Infrastructure.Tests.Receipts;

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
        using var endpoint = new RecordingS3Endpoint(200);
        using var store = StoreFor(endpoint.Url);

        await store.PutAsync("7/abc", [1, 2, 3], Ct);

        var request = Assert.Single(endpoint.Requests);
        Assert.Equal("PUT", request.Method);
        Assert.Equal("/preppa-receipts/7/abc", request.Path);
        Assert.Equal("private, no-store", request.CacheControl);
        Assert.Equal("application/octet-stream", request.ContentType);
    }

    [Fact]
    public async Task Get_Missing_IsNull_AndFailure_IsUnavailable()
    {
        using (var missing = new RecordingS3Endpoint(404))
        using (var store = StoreFor(missing.Url))
        {
            Assert.Null(await store.GetAsync("7/abc", Ct));
            Assert.Equal("/preppa-receipts/7/abc", Assert.Single(missing.Requests).Path);
        }

        using var failing = new RecordingS3Endpoint(500);
        using var broken = StoreFor(failing.Url);
        await Assert.ThrowsAsync<ImageStoreUnavailableException>(() => broken.GetAsync("7/abc", Ct));
    }

    [Fact]
    public async Task Delete_GoesToTheReceiptsBucket()
    {
        using var endpoint = new RecordingS3Endpoint(204);
        using var store = StoreFor(endpoint.Url);

        await store.DeleteAsync("7/abc", Ct);

        var request = Assert.Single(endpoint.Requests);
        Assert.Equal(("DELETE", "/preppa-receipts/7/abc"), (request.Method, request.Path));
    }

    /// <summary>
    /// Today's real failure: a token without the receipts bucket answers 403 AccessDenied. The log tells which store and
    /// which operation failed, and the S3 code, so it is not mistaken for the photos bucket; never the bucket or the key.
    /// </summary>
    [Fact]
    public async Task Forbidden_IsUnavailable_AndTheLogNamesTheStoreOperationAndCode()
    {
        const string AccessDenied = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Error><Code>AccessDenied</Code><Message>Access Denied</Message></Error>";
        using var endpoint = new RecordingS3Endpoint(403, AccessDenied);
        var log = new ListLogger();
        using var store = StoreFor(endpoint.Url, log);

        await Assert.ThrowsAsync<ImageStoreUnavailableException>(() => store.PutAsync("7/secret-key", [1, 2, 3], Ct));

        var line = Assert.Single(log.Lines);
        Assert.Contains("receipts", line, StringComparison.Ordinal);
        Assert.Contains("Put", line, StringComparison.Ordinal);
        Assert.Contains("Forbidden", line, StringComparison.Ordinal);
        Assert.Contains("AccessDenied", line, StringComparison.Ordinal);
        Assert.DoesNotContain("preppa-receipts", line, StringComparison.Ordinal);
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
            new R2Options { AccessKeyId = "test", SecretAccessKey = "test", Bucket = "preppa-photos" },
            "preppa-receipts",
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
}
