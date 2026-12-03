using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Auth;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Customers;

/// <param name="Status">Always <see cref="PendingStatus"/>.</param>
/// <param name="ExpiresAt">The user's contact must reach the cook's bot before this time.</param>
public sealed record PhoneVerificationPendingResponse(string Status, DateTimeOffset ExpiresAt)
{
    public const string PendingStatus = "pending";
}

public static class PhoneEndpoints
{
    /// <summary>
    /// <c>POST /api/customer/phone</c>: the Mini App's <c>requestContact</c> callback. It proves nothing and merges
    /// nothing: it only opens a pending verification for (user, session bot). The phone is verified when the user's
    /// own contact message reaches that bot's webhook (<c>POST /tg/{botId}</c>, <see cref="Telegram.BotWebhookEndpoints"/>).
    /// </summary>
    public static IEndpointRouteBuilder MapPhoneEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/customer").RequireCustomerTenant();

        group.MapPost("phone", StartAsync);

        return endpoints;
    }

    // No body parameter: whatever the client sends (a contact, a phone) is never read.
    private static async Task<Results<Accepted<PhoneVerificationPendingResponse>, UnauthorizedHttpResult>> StartAsync(
        ClaimsPrincipal user,
        OshpazimDbContext db,
        TimeProvider time,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var botId = user.GetBotId();
        var userId = user.GetUserId();

        // Tenant query: the session's cook owns the bot, so another cook's bot id is simply not found.
        var botIsActive = await db.CookBots
            .AnyAsync(bot => bot.BotId == botId && bot.Status == CookBotStatus.Active, cancellationToken);
        if (!botIsActive)
        {
            loggerFactory.CreateLogger("Oshpazim.Api.Customers.PhoneVerification").LogInformation(
                "Phone verification start rejected for user {UserId}: bot {BotId} is unknown or inactive.", userId, botId);
            return TypedResults.Unauthorized();
        }

        var expiresAt = time.GetUtcNow() + PhoneVerificationRequest.Lifetime;

        // phone_verification_requests is a platform table (no cook_id), so there is no tenant clause to add.
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO phone_verification_requests (user_id, bot_id, expires_at, verified_at)
            VALUES ({userId}, {botId}, {expiresAt}, NULL)
            ON CONFLICT (user_id, bot_id) DO UPDATE SET expires_at = EXCLUDED.expires_at, verified_at = NULL
            """, cancellationToken);

        return TypedResults.Accepted(
            (string?)null,
            new PhoneVerificationPendingResponse(PhoneVerificationPendingResponse.PendingStatus, expiresAt));
    }
}
