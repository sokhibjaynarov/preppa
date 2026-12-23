using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Auth;
using Preppa.Api.Cooks;
using Preppa.Api.Customers;
using Preppa.Api.Telegram;
using Preppa.Api.Telegram.Outbox;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Users;
using Telegram.Bot.Types.ReplyMarkups;

namespace Preppa.Api.Addresses;

/// <summary>How far a user's location request has come.</summary>
public enum LocationRequestStatus
{
    None,
    Pending,
    Received,
    Expired,
}

/// <param name="Lat">Only when received.</param>
public sealed record LocationRequestResponse(LocationRequestStatus Status, DateTimeOffset? ExpiresAt, double? Lat, double? Lng);

/// <summary>
/// The map fallback (SPEC "Manzillar va xarita" → "Zaxira yo'l"): <c>POST</c> opens a 10-minute request for (user,
/// session bot) and has the bot send a <c>request_location</c> keyboard; <see cref="LocationMessageHandler"/> records the
/// point; the Mini App polls <c>GET</c>. The same for the customer and (plan decision 7) the cook, through the cook's bot.
/// </summary>
public static class LocationRequestEndpoints
{
    public static IEndpointRouteBuilder MapLocationRequestEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var customer = endpoints.MapGroup("/api/customer").RequireCustomerTenant();
        customer.MapPost("location-request", StartForCustomerAsync).RequireRateLimiting(RateLimits.LocationRequests);
        customer.MapGet("location-request", StatusAsync);

        var cook = endpoints.MapGroup("/api/cook").RequireCookTenant();
        cook.MapPost("location-request", StartForCookAsync).RequireRateLimiting(RateLimits.LocationRequests);
        cook.MapGet("location-request", StatusAsync);

        return endpoints;
    }

    private static async Task<Results<Accepted<LocationRequestResponse>, ProblemHttpResult>> StartForCustomerAsync(
        ClaimsPrincipal user, PreppaDbContext db, BotTexts texts, BotOutbox outbox, TimeProvider time, CancellationToken cancellationToken)
    {
        var userId = user.GetUserId();
        var profile = await db.CookCustomers.AsNoTracking()
            .Where(row => row.UserId == userId)
            .Select(row => new { row.Id, row.CookId, row.CanMessage })
            .SingleOrDefaultAsync(cancellationToken);
        if (profile is null)
        {
            return CustomerProfileEndpoints.ProfileRequired();
        }

        if (!profile.CanMessage)
        {
            return CookProblems.Conflict("write_access_required", "Allow the bot to message you first.");
        }

        // The question goes to their chat, so not while (or after) their data is being erased. The person first, in the
        // erasure's order: the request's row points at theirs.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await ForgottenCustomers.HoldPersonAsync(db, userId, cancellationToken)
            || !await ForgottenCustomers.HoldProfileAsync(db, profile.CookId, profile.Id, cancellationToken))
        {
            return CustomerSession.Ended();
        }

        var started = await StartAsync(user, db, texts, outbox, time, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return TypedResults.Accepted((string?)null, started);
    }

    private static async Task<Accepted<LocationRequestResponse>> StartForCookAsync(
        ClaimsPrincipal user, PreppaDbContext db, BotTexts texts, BotOutbox outbox, TimeProvider time, CancellationToken cancellationToken) =>
        TypedResults.Accepted((string?)null, await StartAsync(user, db, texts, outbox, time, cancellationToken));

    private static async Task<LocationRequestResponse> StartAsync(
        ClaimsPrincipal user, PreppaDbContext db, BotTexts texts, BotOutbox outbox, TimeProvider time, CancellationToken cancellationToken)
    {
        var userId = user.GetUserId();
        var botId = user.GetBotId();
        var cookId = user.GetCookId();
        var expiresAt = time.GetUtcNow() + LocationRequest.Lifetime;

        // location_requests is a platform table (no cook_id): a new request replaces the old one and its point.
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO location_requests (user_id, bot_id, expires_at, lat, lng, received_at, created_at)
            VALUES ({userId}, {botId}, {expiresAt}, NULL, NULL, NULL, {time.GetUtcNow()})
            ON CONFLICT (user_id, bot_id) DO UPDATE
            SET expires_at = EXCLUDED.expires_at, lat = NULL, lng = NULL, received_at = NULL, created_at = EXCLUDED.created_at
            """, cancellationToken);

        var language = await db.Users.AsNoTracking().Where(row => row.Id == userId).Select(row => row.Language).SingleAsync(cancellationToken);
        var button = KeyboardButton.WithRequestLocation(await texts.GetAsync("bot.location_request.button", language, cookId, cancellationToken));
        outbox.Send(
            botId,
            user.GetTelegramUserId(),
            await texts.GetAsync("bot.location_request", language, cookId, cancellationToken),
            new ReplyKeyboardMarkup(button) { ResizeKeyboard = true, OneTimeKeyboard = true },
            expiresAt: expiresAt);
        await db.SaveChangesAsync(cancellationToken);

        return new LocationRequestResponse(LocationRequestStatus.Pending, expiresAt, null, null);
    }

    private static async Task<Ok<LocationRequestResponse>> StatusAsync(
        ClaimsPrincipal user, PreppaDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        var userId = user.GetUserId();
        var botId = user.GetBotId();
        var request = await db.LocationRequests.AsNoTracking()
            .SingleOrDefaultAsync(row => row.UserId == userId && row.BotId == botId, cancellationToken);

        return TypedResults.Ok(request switch
        {
            null => new LocationRequestResponse(LocationRequestStatus.None, null, null, null),
            { ReceivedAt: not null } => new LocationRequestResponse(LocationRequestStatus.Received, request.ExpiresAt, request.Lat, request.Lng),
            _ when request.ExpiresAt <= time.GetUtcNow() => new LocationRequestResponse(LocationRequestStatus.Expired, request.ExpiresAt, null, null),
            _ => new LocationRequestResponse(LocationRequestStatus.Pending, request.ExpiresAt, null, null),
        });
    }
}
