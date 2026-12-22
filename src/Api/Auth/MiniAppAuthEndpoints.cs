using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Telegram;
using Preppa.Infrastructure.Telegram.Auth;
using Preppa.Infrastructure.Users;

namespace Preppa.Api.Auth;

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
    /// <summary><c>POST /api/auth/miniapp</c>: anonymous; the bot's own token and Telegram's public key validate the <c>initData</c>.</summary>
    public static IEndpointRouteBuilder MapMiniAppAuthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/auth/miniapp", LoginAsync).AllowAnonymous().LimitByAddress(AddressLimit.MiniAppSignIn);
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
        PreppaDbContext db,
        IBotTokenProtector protector,
        TelegramUserStore users,
        JwtIssuer jwt,
        IOptions<AuthOptions> authOptions,
        IOptions<TelegramOptions> telegramOptions,
        TimeProvider time,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (request is null || request.BotId <= 0
            || string.IsNullOrWhiteSpace(request.InitData) || request.InitData.Length > BotSignedData.MaxLength)
        {
            return TypedResults.BadRequest();
        }

        var logger = loggerFactory.CreateLogger("Preppa.Api.Auth.MiniAppLogin");

        // Platform code with no tenant: it reads across cooks, so it opts out of the tenant filter.
        var bot = await db.CookBots
            .IgnoreQueryFilters([TenantFilter.Name])
            .TryGetActiveBotTokenAsync(request.BotId, protector, logger, "Mini App login", cancellationToken);
        if (bot is null)
        {
            return TypedResults.Unauthorized();
        }

        var result = InitDataValidator.Validate(
            request.InitData,
            request.BotId,
            bot.Token,
            Convert.FromHexString(telegramOptions.Value.InitDataPublicKey),
            time.GetUtcNow(),
            authOptions.Value.InitDataMaxAge);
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
