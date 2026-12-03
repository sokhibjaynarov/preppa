using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Auth;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Telegram;
using Oshpazim.Infrastructure.Telegram.Auth;
using Oshpazim.Infrastructure.Users;

namespace Oshpazim.Api.Customers;

/// <param name="Contact">The raw <c>requestContact</c> response: <c>contact=...&amp;auth_date=...&amp;hash=...</c>.</param>
public sealed record VerifyPhoneRequest(string Contact);

/// <param name="Phone">The verified phone in E.164.</param>
/// <param name="MergedProfiles">Profiles cooks had added by this phone that now belong to the user.</param>
public sealed record VerifyPhoneResponse(string Phone, int MergedProfiles);

public static class PhoneEndpoints
{
    /// <summary>8 KB, as for <c>initData</c>; a real contact response is well under 1 KB.</summary>
    private const int MaxContactLength = 8192;

    /// <summary>
    /// <c>POST /api/customer/phone</c>: the customer confirms their phone with the contact Telegram signed with
    /// this session's bot token; profiles cooks added by that phone are merged into the customer.
    /// </summary>
    public static IEndpointRouteBuilder MapPhoneEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/customer").RequireCustomerTenant();

        group.MapPost("phone", VerifyAsync);

        return endpoints;
    }

    // The contact string and the phone are personal data: logs carry only failure kinds and ids.
    private static async Task<Results<Ok<VerifyPhoneResponse>, BadRequest, UnauthorizedHttpResult, ForbidHttpResult>> VerifyAsync(
        VerifyPhoneRequest? request,
        ClaimsPrincipal user,
        OshpazimDbContext db,
        IBotTokenProtector protector,
        CustomerProfileMerger merger,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.Contact) || request.Contact.Length > MaxContactLength)
        {
            return TypedResults.BadRequest();
        }

        var logger = loggerFactory.CreateLogger("Oshpazim.Api.Customers.PhoneVerification");
        var botId = user.GetBotId();
        var userId = user.GetUserId();

        // Tenant query: the session's cook owns the bot, so another cook's bot id is simply not found.
        var bot = await db.CookBots
            .AsNoTracking()
            .Where(candidate => candidate.BotId == botId)
            .Select(candidate => new { candidate.TokenEncrypted, candidate.Status })
            .SingleOrDefaultAsync(cancellationToken);
        if (bot is null || bot.Status != CookBotStatus.Active)
        {
            logger.LogInformation("Phone verification rejected for bot {BotId}: unknown or inactive bot.", botId);
            return TypedResults.Unauthorized();
        }

        string botToken;
        try
        {
            botToken = protector.Unprotect(botId, bot.TokenEncrypted);
        }
        catch (CryptographicException)
        {
            // Corrupt row or rotated key. Fail closed; Error reaches Sentry. No exception object: bot id only.
            logger.LogError("The token of bot {BotId} cannot be decrypted.", botId);
            return TypedResults.Unauthorized();
        }

        var result = ContactValidator.Validate(request.Contact, botToken);
        if (!result.IsValid)
        {
            logger.LogWarning("Phone verification rejected for bot {BotId}: {Failure}.", botId, result.Failure);
            return TypedResults.Unauthorized();
        }

        var contact = result.Value!;
        if (contact.UserId != user.GetTelegramUserId())
        {
            logger.LogWarning(
                "Phone verification rejected for user {UserId}: the contact belongs to another Telegram user.", userId);
            return TypedResults.Forbid();
        }

        if (!PhoneNumber.TryNormalize(contact.PhoneNumber, out var phone))
        {
            logger.LogInformation("Phone verification rejected for user {UserId}: not a valid phone number.", userId);
            return TypedResults.BadRequest();
        }

        var merge = await merger.MergeAsync(userId, phone, cancellationToken);
        return TypedResults.Ok(new VerifyPhoneResponse(phone, merge.Merged));
    }
}
