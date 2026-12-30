using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Auth;
using Preppa.Api.Cooks;
using Preppa.Api.Telegram;
using Preppa.Api.Telegram.Outbox;
using Preppa.Domain.Finance;
using Preppa.Domain.Platform;
using Preppa.Infrastructure.Images;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Telegram.Bots;

namespace Preppa.Api.Admin;

/// <summary>
/// "Egasini bo'shatish" (cook handover PR3, docs/superpowers/specs/2026-12-10-cook-handover.md §4, §6, §11 variant A):
/// the owner takes a cook away from its Telegram user. The ownership and the owner's own phone and card change: the bot, its groups, the customers,
/// orders, menus, status and trial stay. The cook's bot stops writing to the old owner (<c>cook_chat_access</c> off, their
/// <c>/today</c> menu cleared), their public site goes off and loses its Instagram (<see cref="CookSites.CloseAsync"/>), unused create-bot requests go, and the old owner's open tokens fail at their next request
/// (<see cref="AdminTokenRevalidation"/>). The cook is then handed over with an ordinary <c>h_</c> link. Refused with 409
/// <c>open_invoices</c> while the cook has an unpaid invoice.
/// </summary>
public static class CookReleaseOwnerEndpoints
{
    public static IEndpointRouteBuilder MapCookReleaseOwnerEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGroup("/api/admin").RequireAuthorization(Policies.Owner)
            .MapPost("cooks/{id:long}/release-owner", ReleaseAsync);
        return endpoints;
    }

    private static async Task<Results<Ok<CookDetailResponse>, NotFound, ValidationProblem, ProblemHttpResult>> ReleaseAsync(
        long id,
        CookBlockRequest? request,
        ClaimsPrincipal user,
        PlatformStats stats,
        PreppaDbContext db,
        ImageUrls urls,
        BotOutbox outbox,
        AfterCommit afterCommit,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        var reason = request?.Reason?.Trim() ?? "";
        if (reason.Length is < CookBlockEndpoints.MinReasonLength or > CookBlockEndpoints.MaxReasonLength)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["reason"] = [$"From {CookBlockEndpoints.MinReasonLength} to {CookBlockEndpoints.MaxReasonLength} characters."],
            });
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // NO KEY, as the handover acceptance and link creation take it: their audit rows (cook_id FK) do not wait on it.
        var owners = await db.Database
            .SqlQuery<long?>($"SELECT owner_user_id AS \"Value\" FROM cooks WHERE id = {id} FOR NO KEY UPDATE")
            .ToListAsync(cancellationToken);
        if (owners is not [var ownerUserId])
        {
            return TypedResults.NotFound();
        }

        if (ownerUserId is not long oldOwner)
        {
            return CookProblems.Conflict("cook_has_no_owner", "The cook has no owner.");
        }

        // An unpaid invoice is this owner's: left open, its reminders, pay buttons and past_due would reach the next one.
        // No invoice appears behind this count: whoever writes one takes the cook row FOR UPDATE first, so it either
        // committed before the lock above was ours, or waits for us and finds a cook without an owner.
        var openInvoices = await db.Invoices.IgnoreQueryFilters([TenantFilter.Name])
            .CountAsync(row => row.CookId == id && row.Status == InvoiceStatus.Pending, cancellationToken);
        if (openInvoices > 0)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "open_invoices",
                extensions: new Dictionary<string, object?> { ["code"] = "open_invoices", ["count"] = openInvoices });
        }

        var now = time.GetUtcNow();
        var hadCard = await db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
            .Where(row => row.Id == id).Select(row => row.PaymentDetails != null).SingleAsync(cancellationToken);
        var oldOwnerTelegramId = await db.Users.IgnoreQueryFilters([TenantFilter.Name])
            .Where(row => row.Id == oldOwner).Select(row => row.TelegramUserId).SingleAsync(cancellationToken);
        var botId = await db.CookBots.IgnoreQueryFilters([TenantFilter.Name]).Linked()
            .Where(row => row.CookId == id).Select(row => (long?)row.BotId).SingleOrDefaultAsync(cancellationToken);

        await db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).Where(row => row.Id == id)
            // The phone and the card are the owner's own (the new owner gives theirs): the old owner's go with them, so
            // no customer transfers money to someone who no longer runs the kitchen.
            .ExecuteUpdateAsync(set => set
                .SetProperty(row => row.OwnerUserId, (long?)null)
                .SetProperty(row => row.Phone, (string?)null)
                .SetProperty(row => row.PaymentDetails, (string?)null), cancellationToken);
        await db.BotCreationRequests.IgnoreQueryFilters([TenantFilter.Name])
            .Where(row => row.CookId == id && row.UsedAt == null)
            .ExecuteDeleteAsync(cancellationToken);
        if (botId is long bot)
        {
            // The bot writes to the cook only after the new owner presses Start in it (CookBotUpdateHandler).
            await db.CookBots.IgnoreQueryFilters([TenantFilter.Name])
                .Where(row => row.BotId == bot)
                .ExecuteUpdateAsync(set => set.SetProperty(row => row.CookChatAccess, false).SetProperty(row => row.CookChatAccessAt, now), cancellationToken);

            // An empty chat scope: the old owner's chat falls back to the bot's ordinary (customer) commands.
            if (oldOwnerTelegramId is long chat)
            {
                outbox.SetCommands(bot, chat, []);
            }
        }

        // A courier link opens personal stops and phones: the old owner (or whoever they gave it to) loses it too.
        var revokedLinks = await db.CourierLinks.IgnoreQueryFilters([TenantFilter.Name])
            .Where(link => link.CookId == id && link.Token != null)
            .ExecuteUpdateAsync(set => set.SetProperty(link => link.Token, (string?)null).SetProperty(link => link.RevokedAt, now), cancellationToken);

        // The site is on the open internet under the old owner's Instagram: off until the new one turns it on.
        var siteClosed = await CookSites.CloseAsync(db, id, now, cancellationToken);

        db.AuditLog.Add(new AuditLogEntry
        {
            ActorType = AuditActorType.Owner,
            ActorUserId = user.GetUserId(),
            CookId = id,
            Action = Telegram.Platform.CookRegistration.OwnerChanged,
            Entity = "cooks",
            EntityId = id.ToString(CultureInfo.InvariantCulture),
            Before = JsonSerializer.Serialize(new { owner_user_id = oldOwner }),
            // Never the card itself: only that it was cleared.
            After = JsonSerializer.Serialize(new { owner_user_id = (long?)null, courier_links_revoked = revokedLinks, payment_details_cleared = hadCard, site_closed = siteClosed }),
            Reason = reason,
            CreatedAt = now,
        });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        afterCommit.Run();

        return (await AdminCookCard.GetAsync(id, user, stats, db, urls, cancellationToken)).Result switch
        {
            Ok<CookDetailResponse> ok => ok,
            _ => TypedResults.NotFound(),
        };
    }
}
