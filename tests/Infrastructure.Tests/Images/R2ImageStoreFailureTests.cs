using System.Net;
using System.Net.Sockets;
using Amazon.S3;
using Oshpazim.Infrastructure.Images;

namespace Oshpazim.Infrastructure.Tests.Images;

/// <summary>
/// A failed R2 call must surface as <see cref="ImageStoreUnavailableException"/> (the API answers 503), never as an
/// SDK exception (500). No real R2: a local listener plays the S3 endpoint.
/// </summary>
public sealed class R2ImageStoreFailureTests
{
    private static readonly byte[] Content = [1, 2, 3];

    [Theory]
    [InlineData(500)]
    [InlineData(503)]
    public async Task Put_WhenEndpointAnswersServerError_IsUnavailable(int status)
    {
        using var endpoint = FakeEndpoint.Answering(status);
        using var store = StoreFor(endpoint.Url);

        await Assert.ThrowsAsync<ImageStoreUnavailableException>(
            () => store.PutAsync("k.webp", Content, "image/webp", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Put_WhenPortIsClosed_IsUnavailable()
    {
        using var store = StoreFor(ClosedPortUrl());

        await Assert.ThrowsAsync<ImageStoreUnavailableException>(
            () => store.PutAsync("k.webp", Content, "image/webp", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Put_WhenEndpointDoesNotAnswerInTime_IsUnavailable()
    {
        using var endpoint = FakeEndpoint.Silent();
        using var store = StoreFor(endpoint.Url, timeout: TimeSpan.FromMilliseconds(300));

        await Assert.ThrowsAsync<ImageStoreUnavailableException>(
            () => store.PutAsync("k.webp", Content, "image/webp", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Get_WhenEndpointFails_IsUnavailable_ButNotFoundIsNull()
    {
        using (var failing = FakeEndpoint.Answering(500))
        using (var store = StoreFor(failing.Url))
        {
            await Assert.ThrowsAsync<ImageStoreUnavailableException>(() => store.GetAsync("k.webp", TestContext.Current.CancellationToken));
        }

        using var missing = FakeEndpoint.Answering(404);
        using var other = StoreFor(missing.Url);
        Assert.Null(await other.GetAsync("k.webp", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Delete_WhenEndpointFails_IsUnavailable()
    {
        using var endpoint = FakeEndpoint.Answering(503);
        using var store = StoreFor(endpoint.Url);

        await Assert.ThrowsAsync<ImageStoreUnavailableException>(() => store.DeleteAsync("k.webp", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Put_WhenCallerCancels_StaysCancellation()
    {
        using var endpoint = FakeEndpoint.Silent();
        using var store = StoreFor(endpoint.Url);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        var error = await Record.ExceptionAsync(() => store.PutAsync("k.webp", Content, "image/webp", cancellation.Token));

        Assert.IsAssignableFrom<OperationCanceledException>(error);
    }

    /// <summary>
    /// A silent or hung R2 fails in bounded time (the SDK default is the HttpClient's 100 s, times its retries): 30 s per
    /// attempt, at most 2 retries.
    /// </summary>
    [Fact]
    public void ProductionConfig_HasABoundedTimeout_AndTwoRetries()
    {
        var config = R2ImageStore.CreateConfig(
            new R2Options { AccountId = "account", AccessKeyId = "test", SecretAccessKey = "test", Bucket = "bucket" });

        Assert.Equal(TimeSpan.FromSeconds(30), config.Timeout);
        Assert.Equal(2, config.MaxErrorRetry);
    }

    [Fact]
    public void NotConfigured_IsToldApartFromAFailure()
    {
        Assert.True(new ImageStoreUnavailableException().IsNotConfigured);
        Assert.False(new ImageStoreUnavailableException(new HttpRequestException()).IsNotConfigured);
    }

    private static R2ImageStore StoreFor(string url, TimeSpan? timeout = null) =>
        new(
            new R2Options { AccessKeyId = "test", SecretAccessKey = "test", Bucket = "bucket" },
            new AmazonS3Config
            {
                ServiceURL = url,
                AuthenticationRegion = "auto",
                ForcePathStyle = true,
                MaxErrorRetry = 0,
                Timeout = timeout ?? TimeSpan.FromSeconds(10),
            },
            disablePayloadSigning: false);

    private static string ClosedPortUrl()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return $"http://127.0.0.1:{port}";
    }

    private sealed class FakeEndpoint : IDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly CancellationTokenSource _stop = new();

        private FakeEndpoint(int? status)
        {
            var port = ((IPEndPoint)FreePort()).Port;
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

                    if (status is { } code)
                    {
                        context.Response.StatusCode = code;
                        context.Response.Close();
                    }
                    else
                    {
                        _ = Task.Delay(Timeout.Infinite, _stop.Token).ContinueWith(_ => { }, TaskScheduler.Default);
                    }
                }
            });
        }

        public string Url { get; }

        public static FakeEndpoint Answering(int status) => new(status);

        public static FakeEndpoint Silent() => new(null);

        public void Dispose()
        {
            _stop.Cancel();
            _listener.Close();
            _stop.Dispose();
        }

        private static EndPoint FreePort()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var endpoint = probe.LocalEndpoint;
            probe.Stop();
            return endpoint;
        }
    }
}
