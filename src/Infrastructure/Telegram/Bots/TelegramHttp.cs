namespace Oshpazim.Infrastructure.Telegram.Bots;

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
        Client = new HttpClient(handler) { Timeout = RequestTimeout };
    }

    public HttpClient Client { get; }

    public void Dispose() => Client.Dispose();
}
