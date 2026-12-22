using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Net.Http.Headers;
using Preppa.Api.Auth;
using Preppa.Api.Owner;

namespace Preppa.Api.ClientErrors;

/// <summary>
/// Errors in people's browsers (SPEC "Brauzerdagi xatolar"), each one line of the log; nothing is stored. Anonymous, because
/// an app that did not start has no session: so the text is cleaned here again (<see cref="ClientErrorScrubber"/>), and the
/// lines are limited per visitor address and for everybody together (<see cref="ClientErrorBudget"/>). The apps ignore every
/// answer.
/// </summary>
public static class ClientErrorEndpoints
{
    private const int MaxBodyBytes = 16 * 1024;

    /// <summary>Between two messages to the owners about one app.</summary>
    private static readonly TimeSpan AlertInterval = TimeSpan.FromHours(6);

    public static IServiceCollection AddClientErrors(this IServiceCollection services)
    {
        services.AddOptions<ClientErrorOptions>().BindConfiguration(ClientErrorOptions.SectionName)
            .Validate(options => options.Burst > 0, "ClientErrors:Burst must be above 0.")
            .ValidateOnStart();
        return services.AddSingleton<ClientErrorBudget>();
    }

    public static IEndpointRouteBuilder MapClientErrorEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/client-errors", ReportAsync).AllowAnonymous().LimitByAddress(AddressLimit.ClientErrors);
        endpoints.MapPost("/api/client-errors/csp", ReportCspAsync).AllowAnonymous().LimitByAddress(AddressLimit.CspReports);
        return endpoints;
    }

    private static async Task<Results<NoContent, StatusCodeHttpResult, ProblemHttpResult>> ReportAsync(
        HttpContext context, ClientErrorBudget budget, ILogger<ClientErrorReport> logger, CancellationToken cancellationToken)
    {
        var (request, refusal) = await ReadAsync<ClientErrorRequest>(context.Request, ["application/json"], cancellationToken);
        if (request?.ToReport() is not { } report)
        {
            return TypedResults.StatusCode(refusal ?? StatusCodes.Status400BadRequest);
        }

        if (!budget.TryTake(report.IsBrokenScreen ? ClientErrorBudget.BrokenScreens : ClientErrorBudget.OtherErrors))
        {
            return RateLimits.TooManyRequests();
        }

        logger.Log(
            report.IsBrokenScreen ? LogLevel.Error : LogLevel.Warning,
            "Client error in {App} ({Kind}) at {Route}: {Message} | {Stack}",
            report.App, report.Kind, report.Route ?? "unknown route", report.Message, report.Stack ?? "no stack");
        if (report.IsBrokenScreen)
        {
            await AlertOwnersAsync(context.RequestServices, report, logger);
        }

        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, StatusCodeHttpResult, ProblemHttpResult>> ReportCspAsync(
        HttpContext context, ClientErrorBudget budget, ILogger<CspViolation> logger, CancellationToken cancellationToken)
    {
        var (body, refusal) = await ReadAsync<JsonElement>(
            context.Request, ["application/csp-report", "application/reports+json"], cancellationToken);
        if (refusal is not null || CspViolation.ReadAll(body) is not { } violations)
        {
            return TypedResults.StatusCode(refusal ?? StatusCodes.Status400BadRequest);
        }

        foreach (var violation in violations)
        {
            if (!budget.TryTake(ClientErrorBudget.CspReports))
            {
                return RateLimits.TooManyRequests();
            }

            logger.LogWarning("CSP: {Directive} blocked {Blocked} on {Page}", violation.Directive, violation.Blocked, violation.Page);
        }

        return TypedResults.NoContent();
    }

    /// <summary>
    /// The body, or the status that refuses it. The content type counts: a page of any site can make its visitors post a
    /// plain text or a form here, but JSON only after a CORS answer, which the API never gives.
    /// </summary>
    private static async Task<(T? Body, int? Refusal)> ReadAsync<T>(
        HttpRequest request, string[] contentTypes, CancellationToken cancellationToken)
    {
        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var contentType)
            || !contentTypes.Contains(contentType.MediaType.Value, StringComparer.OrdinalIgnoreCase))
        {
            return (default, StatusCodes.Status415UnsupportedMediaType);
        }

        if (request.ContentLength > MaxBodyBytes)
        {
            return (default, StatusCodes.Status413PayloadTooLarge);
        }

        try
        {
            var bytes = new byte[MaxBodyBytes + 1];
            var length = await request.Body.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, cancellationToken);
            return length > MaxBodyBytes
                ? (default, StatusCodes.Status413PayloadTooLarge)
                : (JsonSerializer.Deserialize<T>(bytes.AsSpan(0, length), JsonSerializerOptions.Web), null);
        }
        catch (JsonException)
        {
            return (default, StatusCodes.Status400BadRequest);
        }
        catch (BadHttpRequestException problem)
        {
            return (default, problem.StatusCode); // the connection broke off, or the body came too slowly
        }
    }

    /// <summary>Every owner, at most once in <see cref="AlertInterval"/> per app. Without a database there is only the log line.</summary>
    private static async Task AlertOwnersAsync(IServiceProvider services, ClientErrorReport report, ILogger logger)
    {
        // Telegram makes a link of any "name.com" in a plain text, and a stranger may have written this one: the word joiner
        // (invisible) after a dot breaks it.
        var message = report.Message.Replace(".", ".\u2060", StringComparison.Ordinal);
        try
        {
            // Not the request's token: a page that misses a chunk reloads at once, and its alert is still due.
            await ThrottledOwnerAlert.SendAsync(
                services, $"client-error:{report.App}", AlertInterval, "owner.client_error", onlyOwnerTelegramIds: null, CancellationToken.None,
                ("app", report.App), ("kind", report.Kind), ("message", message));
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The owners could not be told about a client error in {App}.", report.App);
        }
    }
}
