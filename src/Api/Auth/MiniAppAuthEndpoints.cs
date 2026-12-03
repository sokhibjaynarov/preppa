using System.Security.Cryptography;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Oshpazim.Domain.Cooks;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using Oshpazim.Infrastructure.Telegram;
using Oshpazim.Infrastructure.Telegram.Auth;
using Oshpazim.Infrastructure.Users;

namespace Oshpazim.Api.Auth;

public sealed record MiniAppLoginRequest(long BotId, string InitData);

public sealed record MiniAppLoginResponse(
    string Token,
    DateTimeOffset ExpiresAt,
    long UserId,
    long CookId,
    IReadOnlyList<string> Roles);

public static class MiniAppAuthEndpoints
{
    /// <summary>8 KB of <c>initData</c>; a real one is well under 2 KB.</summary>
    private const int MaxInitDataLength = 8192;

    /// <summary><c>POST /api/auth/miniapp</c>: anonymous; the bot's own token validates the <c>initData</c>.</summary>
    public static IEndpointRouteBuilder MapMiniAppAuthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/auth/miniapp", LoginAsync).AllowAnonymous();
        return endpoints;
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
            || string.IsNullOrWhiteSpace(request.InitData) || request.InitData.Length > MaxInitDataLength)
        {
            return TypedResults.BadRequest();
        }

        var logger = loggerFactory.CreateLogger("Oshpazim.Api.Auth.MiniAppLogin");

        // Platform code with no tenant: it reads across cooks, so it opts out of the tenant filter.
        var bot = await db.CookBots
            .IgnoreQueryFilters([TenantFilter.Name])
            .AsNoTracking()
            .Where(candidate => candidate.BotId == request.BotId)
            .Select(candidate => new { candidate.CookId, candidate.TokenEncrypted, candidate.Status })
            .SingleOrDefaultAsync(cancellationToken);

        // The same 401 for an unknown and an inactive bot: the response does not say which bots exist.
        if (bot is null || bot.Status != CookBotStatus.Active)
        {
            logger.LogInformation("Mini App login rejected for bot {BotId}: unknown or inactive bot.", request.BotId);
            return TypedResults.Unauthorized();
        }

        string botToken;
        try
        {
            botToken = protector.Unprotect(request.BotId, bot.TokenEncrypted);
        }
        catch (CryptographicException)
        {
            // Corrupt row or rotated key. Fail closed; Error reaches Sentry. No exception object: bot id only.
            logger.LogError("The token of bot {BotId} cannot be decrypted.", request.BotId);
            return TypedResults.Unauthorized();
        }

        var result = InitDataValidator.Validate(request.InitData, botToken, time.GetUtcNow(), authOptions.Value.InitDataMaxAge);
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

        // Cook only in the app of the cook they own; in another cook's app they are a customer.
        string[] roles = isOwner ? [Roles.Customer, Roles.Cook] : [Roles.Customer];
        var token = jwt.IssueMiniApp(userId, telegramUser.Id, bot.CookId, request.BotId, roles);

        return TypedResults.Ok(new MiniAppLoginResponse(token.Token, token.ExpiresAt, userId, bot.CookId, roles));
    }
}
