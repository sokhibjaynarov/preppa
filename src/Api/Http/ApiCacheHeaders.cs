using Microsoft.Extensions.Primitives;

namespace Preppa.Api.Http;

public static class ApiCacheHeaders
{
    /// <summary>
    /// Every answer under <c>/api</c> is <c>Cache-Control: no-store</c>, errors and downloads too: it is somebody's data or a
    /// state of the moment. An endpoint that wants to be cached says so with its own header (<c>GET /api/maps/config</c>);
    /// Hangfire's versioned script and style files say it with <c>Expires</c>.
    /// </summary>
    public static IApplicationBuilder UseNoStoreForApi(this IApplicationBuilder app) =>
        app.Use((context, next) =>
        {
            // Routing ignores the case of a path, so this does too.
            if (context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
            {
                context.Response.OnStarting(
                    static state =>
                    {
                        var headers = ((HttpResponse)state).Headers;
                        if (StringValues.IsNullOrEmpty(headers.CacheControl) && StringValues.IsNullOrEmpty(headers.Expires))
                        {
                            headers.CacheControl = "no-store";
                        }

                        return Task.CompletedTask;
                    },
                    context.Response);
            }

            return next(context);
        });
}
