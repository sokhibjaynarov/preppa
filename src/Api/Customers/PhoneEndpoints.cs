using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Oshpazim.Api.Auth;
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
        if (request is null || string.IsNullOrWhiteSpace(request.Contact) || request.Contact.Length > BotSignedData.MaxLength)
        {
            return TypedResults.BadRequest();
        }

        var logger = loggerFactory.CreateLogger("Oshpazim.Api.Customers.PhoneVerification");
        var botId = user.GetBotId();
        var userId = user.GetUserId();

        // Tenant query: the session's cook owns the bot, so another cook's bot id is simply not found.
        var bot = await db.CookBots.TryGetActiveBotTokenAsync(botId, protector, logger, "Phone verification", cancellationToken);
        if (bot is null)
        {
            return TypedResults.Unauthorized();
        }

        var result = ContactValidator.Validate(request.Contact, bot.Token);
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

        // Telegram's phone_number is always international: never read nine digits as a local Uzbek number.
        if (!PhoneNumber.TryNormalizeInternational(contact.PhoneNumber, out var phone))
        {
            logger.LogInformation("Phone verification rejected for user {UserId}: not a valid phone number.", userId);
            return TypedResults.BadRequest();
        }

        var merge = await merger.MergeAsync(userId, phone, cancellationToken);
        return TypedResults.Ok(new VerifyPhoneResponse(phone, merge.Merged));
    }
}
