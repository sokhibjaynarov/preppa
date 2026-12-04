using Microsoft.AspNetCore.Http.HttpResults;

namespace Oshpazim.Api.Cooks;

/// <summary>ProblemDetails with a machine-readable <c>code</c> (snake_case) that the Mini App maps to its own text.</summary>
internal static class CookProblems
{
    public static ProblemHttpResult Problem(int status, string code, string title, params (string Key, object? Value)[] extra)
    {
        var extensions = new Dictionary<string, object?> { ["code"] = code };
        foreach (var (key, value) in extra)
        {
            extensions[key] = value;
        }

        return TypedResults.Problem(statusCode: status, title: title, extensions: extensions);
    }

    public static ProblemHttpResult BadRequest(string code, string title, params (string Key, object? Value)[] extra) =>
        Problem(StatusCodes.Status400BadRequest, code, title, extra);

    public static ProblemHttpResult Conflict(string code, string title, params (string Key, object? Value)[] extra) =>
        Problem(StatusCodes.Status409Conflict, code, title, extra);

    public static ProblemHttpResult NotFound(string code, string title) =>
        Problem(StatusCodes.Status404NotFound, code, title);
}
