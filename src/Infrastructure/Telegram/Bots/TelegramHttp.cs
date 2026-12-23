using System.Net;

namespace Preppa.Infrastructure.Telegram.Bots;

/// <summary>
/// The one <see cref="HttpClient"/> for Bot API calls. Deliberately not from <c>IHttpClientFactory</c>: its logging
/// handlers (and Sentry's HTTP breadcrumbs) record request URLs, and every Bot API URL carries the bot token
/// (<c>/bot&lt;token&gt;/method</c>). Tests replace it with one over a fake Bot API handler.
/// </summary>
public sealed class TelegramHttp : IDisposable
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(60);

    public TelegramHttp()
        : this(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
    {
    }

    public TelegramHttp(HttpMessageHandler handler)
    {
        Client = new HttpClient(new WholeAnswerHandler(handler)) { Timeout = RequestTimeout };
    }

    public HttpClient Client { get; }

    public void Dispose() => Client.Dispose();

    /// <summary>
    /// Reads a 2xx answer to its end here, where its status is still known: <see cref="HttpClient"/> forgets it when the rest
    /// does not come, and a message that Telegram took would look like one it never answered.
    /// </summary>
    private sealed class WholeAnswerHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = await base.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return response;
            }

            try
            {
                await response.Content.LoadIntoBufferAsync(cancellationToken);
                return response;
            }
            catch (Exception exception)
            {
                // The time limit or a stop as well: Telegram did it before either of them.
                response.Dispose();
                throw new AnswerCutOffException(response.StatusCode, exception);
            }
        }
    }
}

/// <summary>Telegram answered with <paramref name="statusCode"/> (2xx), but the rest of its answer never came.</summary>
public sealed class AnswerCutOffException(HttpStatusCode statusCode, Exception cause)
    : Exception("The answer of the Bot API was cut off.", cause)
{
    public HttpStatusCode StatusCode { get; } = statusCode;
}
