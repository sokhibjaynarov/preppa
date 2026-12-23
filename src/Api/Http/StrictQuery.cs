namespace Preppa.Api.Http;

public static class StrictQuery
{
    /// <summary>
    /// A NUL character in the query is 400 for every endpoint, as in a body (<see cref="Json.StrictJson"/>): PostgreSQL cannot
    /// compare a text with it, and a search would end in 500. It can only come percent-encoded: a person's own "%00" is "%2500".
    /// </summary>
    public static IApplicationBuilder UseStrictQuery(this IApplicationBuilder app) =>
        app.Use((context, next) =>
        {
            if (context.Request.QueryString.Value?.Contains("%00", StringComparison.Ordinal) != true)
            {
                return next(context);
            }

            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return Task.CompletedTask;
        });
}
