using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using Oshpazim.Infrastructure.Telegram;
using Oshpazim.Infrastructure.Telegram.Auth;
using Oshpazim.Infrastructure.Users;

namespace Oshpazim.Api.Auth;

public sealed record MiniAppLoginRequest(long BotId, string InitData);

public sealed record MiniAppPreviewResponse(string Token, DateTimeOffset ExpiresAt);

public sealed record MiniAppLoginResponse(
    string Token,
    DateTimeOffset ExpiresAt,
    long UserId,
    long CookId,
    IReadOnlyList<string> Roles);

public static class MiniAppAuthEndpoints
{
    /// <summary><c>POST /api/auth/miniapp</c>: anonymous; the bot's own token validates the <c>initData</c>.</summary>
    public static IEndpointRouteBuilder MapMiniAppAuthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/auth/miniapp", LoginAsync).AllowAnonymous();
        endpoints.MapPost("/api/auth/miniapp/preview", Preview).RequireAuthorization(Policies.Cook);
        return endpoints;
    }

    /// <summary>
    /// <c>POST /api/auth/miniapp/preview</c>: the cook's "Mijoz ko'rinishi". A separate customer session for the same user,
    /// cook and bot, marked read-only: every writing <c>/api/customer</c> endpoint refuses it (403 <c>cook_preview</c>).
    /// Not for an admin acting as the cook (step 14 plan decision 3): 403 <c>impersonation_not_allowed</c>.
    /// </summary>
    private static Results<Ok<MiniAppPreviewResponse>, ProblemHttpResult> Preview(System.Security.Claims.ClaimsPrincipal user, JwtIssuer jwt)
    {
        if (user.GetImpersonation() is not null)
        {
            return Cooks.CookProblems.Problem(
                StatusCodes.Status403Forbidden, "impersonation_not_allowed", "Not allowed while acting as the cook.");
        }

        var notAfter = long.TryParse(user.FindFirst("exp")?.Value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var exp)
            ? DateTimeOffset.FromUnixTimeSeconds(exp)
            : DateTimeOffset.MaxValue;
        var token = jwt.IssueMiniAppPreview(user.GetUserId(), user.GetTelegramUserId(), user.GetCookId(), user.GetBotId(), notAfter);
        return TypedResults.Ok(new MiniAppPreviewResponse(token.Token, token.ExpiresAt));
    }

    private static async Task<Results<Ok<MiniAppLoginResponse>, UnauthorizedHttpResult, BadRequest>> LoginAsync(
        MiniAppLoginRequest? request,
        OshpazimDbContext db,
        IBotTokenProtector protector,
        TelegramUserStore users,
        JwtIssuer jwt,
        IOptions<AuthOptions> authOptions,
        TimeProvider time,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (request is null || request.BotId <= 0
            || string.IsNullOrWhiteSpace(request.InitData) || request.InitData.Length > BotSignedData.MaxLength)
        {
            return TypedResults.BadRequest();
        }

        var logger = loggerFactory.CreateLogger("Oshpazim.Api.Auth.MiniAppLogin");

        // Platform code with no tenant: it reads across cooks, so it opts out of the tenant filter.
        var bot = await db.CookBots
            .IgnoreQueryFilters([TenantFilter.Name])
            .TryGetActiveBotTokenAsync(request.BotId, protector, logger, "Mini App login", cancellationToken);
        if (bot is null)
        {
            return TypedResults.Unauthorized();
        }

        var result = InitDataValidator.Validate(request.InitData, bot.Token, time.GetUtcNow(), authOptions.Value.InitDataMaxAge);
        if (!result.IsValid)
        {
            logger.LogWarning(
                "Mini App login rejected for bot {BotId}: {Failure}.", request.BotId, result.Failure);
            return TypedResults.Unauthorized();
        }

        var telegramUser = result.Value!;
        var userId = await users.UpsertAsync(telegramUser, cancellationToken);

        var isOwner = await db.Cooks
            .IgnoreQueryFilters([TenantFilter.Name])
            .AsNoTracking()
            .AnyAsync(cook => cook.Id == bot.CookId && cook.OwnerUserId == userId, cancellationToken);

        // Cook only in the app of the cook they own (and not a customer there: their "customer view" is a separate,
        // read-only session, POST /api/auth/miniapp/preview); in another cook's app they are a customer.
        string[] roles = isOwner ? [Roles.Cook] : [Roles.Customer];
        var token = jwt.IssueMiniApp(userId, telegramUser.Id, bot.CookId, request.BotId, roles);

        return TypedResults.Ok(new MiniAppLoginResponse(token.Token, token.ExpiresAt, userId, bot.CookId, roles));
    }
}
