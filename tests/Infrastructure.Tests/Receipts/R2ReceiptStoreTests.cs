using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Amazon.S3;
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

    private static R2ReceiptStore StoreFor(string url) =>
        new(
            new R2Options { AccessKeyId = "test", SecretAccessKey = "test", Bucket = "oshpazim-photos" },
            "oshpazim-receipts",
            new AmazonS3Config { ServiceURL = url, AuthenticationRegion = "auto", ForcePathStyle = true, MaxErrorRetry = 0, Timeout = TimeSpan.FromSeconds(10) },
            disablePayloadSigning: false);

    private sealed record Recorded(string Method, string Path, string? CacheControl, string? ContentType);

    private sealed class RecordingEndpoint : IDisposable
    {
        private readonly HttpListener _listener = new();

        public RecordingEndpoint(int status)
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
                    context.Response.Close();
                }
            });
        }

        public string Url { get; }

        public ConcurrentQueue<Recorded> Requests { get; } = new();

        public void Dispose() => _listener.Close();
    }
}
