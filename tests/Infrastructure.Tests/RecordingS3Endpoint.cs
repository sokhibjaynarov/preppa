using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace Preppa.Infrastructure.Tests;

/// <summary>One S3 request a <see cref="RecordingS3Endpoint"/> received (path-style: <c>/&lt;bucket&gt;/&lt;key&gt;</c>).</summary>
internal sealed record RecordedS3Request(string Method, string Path, string? CacheControl, string? ContentType, byte[] Body);

/// <summary>
/// A local plain-HTTP stand-in for R2: records every request and answers each with the same status (and body), a HEAD
/// with <c>headStatus</c> when given. The stores under test point their S3 client at <see cref="Url"/> with payload
/// signing on (the SDK refuses unsigned payloads over HTTP).
/// </summary>
internal sealed class RecordingS3Endpoint : IDisposable
{
    private readonly HttpListener _listener = new();

    public RecordingS3Endpoint(int status, string? body = null, int? headStatus = null)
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
                byte[] received;
                using (var drain = new MemoryStream())
                {
                    await request.InputStream.CopyToAsync(drain);
                    received = drain.ToArray();
                }

                Requests.Enqueue(new RecordedS3Request(
                    request.HttpMethod, request.Url!.AbsolutePath, request.Headers["Cache-Control"], request.ContentType, received));
                var head = request.HttpMethod == "HEAD";
                context.Response.StatusCode = head ? headStatus ?? status : status;
                if (body is not null && !head)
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

    public ConcurrentQueue<RecordedS3Request> Requests { get; } = new();

    public void Dispose() => _listener.Close();
}
