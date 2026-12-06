using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;
using Oshpazim.Api.Auth;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Telegram;

namespace Oshpazim.Api.Admin;

public sealed record ImpersonationStartRequest(string? Reason, bool Write);

/// <param name="Url">The Mini App with the one-time code in its fragment: <c>{Telegram:MiniAppUrl}#imp=&lt;code&gt;</c>.</param>
/// <param name="ExpiresAt">When the session ends (30 minutes from now).</param>
public sealed record ImpersonationStartResponse(string Url, DateTimeOffset ExpiresAt);

/// <summary>
/// "Oshpaz nomidan kirish" from the admin panel (<see cref="ImpersonationSessions"/>): the one admin write open to support
/// (read-only sessions only; a writing session is the owner's).
/// </summary>
public static class ImpersonationEndpoints
{
    public static IEndpointRouteBuilder MapImpersonationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGroup("/api/admin").RequireAuthorization(Policies.Admin)
            .MapPost("cooks/{id:long}/impersonation", StartAsync);
        return endpoints;
    }

    private static async Task<Results<Ok<ImpersonationStartResponse>, ValidationProblem, ForbidHttpResult, NotFound, ProblemHttpResult>> StartAsync(
        long id,
        ImpersonationStartRequest? request,
        ClaimsPrincipal user,
        ImpersonationSessions sessions,
        IOptions<TelegramOptions> telegram,
        CancellationToken cancellationToken)
    {
        var reason = request?.Reason?.Trim() ?? "";
        if (request is null || reason.Length is < ImpersonationSessions.MinReasonLength or > ImpersonationSessions.MaxReasonLength)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["reason"] = [$"From {ImpersonationSessions.MinReasonLength} to {ImpersonationSessions.MaxReasonLength} characters."],
            });
        }

        if (!AdminTokenRevalidation.TryParseRole(user.FindFirst(AuthClaims.Role)?.Value, out var role)
            || (request.Write && role != AdminRole.Owner))
        {
            return TypedResults.Forbid();
        }

        // Without the Mini App there is nowhere to open the session: no session, no audit row.
        var miniAppUrl = telegram.Value.MiniAppUrl;
        if (string.IsNullOrEmpty(miniAppUrl))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Mini App URL is not configured");
        }

        if (await sessions.StartAsync(user.GetUserId(), role, id, reason, request.Write, cancellationToken) is not { } started)
        {
            return TypedResults.NotFound();
        }

        return TypedResults.Ok(new ImpersonationStartResponse(miniAppUrl + "#imp=" + started.Code, started.ExpiresAt));
    }
}
