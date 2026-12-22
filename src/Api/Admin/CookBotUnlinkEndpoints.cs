using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Auth;
using Preppa.Api.Telegram;
using Preppa.Api.Telegram.Platform;
using Preppa.Api.Telegram.Provisioning;
using Preppa.Domain.Cooks;
using Preppa.Domain.Platform;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Telegram.Bots;

namespace Preppa.Api.Admin;

/// <summary>
/// "Botni uzish" of the cook card (owner only, audited with a reason): a bot that is gone for good (deleted in BotFather,
/// so no new token will ever come) is taken off its cook, who gets a "Botimni yaratish" button for another one. The row
/// stays, <c>disabled</c>, and the next bot takes its place (<see cref="ManagedBotHandler"/>): once it is added to the
/// cook's groups with the same link, they come back with their addresses. Only for a bot that no longer works: a
/// working one would stay in the groups with nobody behind it.
/// </summary>
public static class CookBotUnlinkEndpoints
{
    public static IEndpointRouteBuilder MapCookBotUnlinkEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGroup("/api/admin").RequireAuthorization(Policies.Owner)
            .MapPost("cooks/{id:long}/bot/unlink", UnlinkAsync);
        return endpoints;
    }

    private static async Task<Results<NoContent, NotFound, ValidationProblem, ProblemHttpResult>> UnlinkAsync(
        long id,
        CookBlockRequest? request,
        ClaimsPrincipal user,
        PreppaDbContext db,
        BotSetup setup,
        PlatformAlerts alerts,
        CreateBotButton createBot,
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

        try
        {
            await createBot.PrepareAsync(cancellationToken);
        }
        catch (BotCallFailedException)
        {
            return TypedResults.Problem(title: "Telegram did not answer.", statusCode: StatusCodes.Status502BadGateway);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var bot = await setup.LockedBotAsync(id, cancellationToken);
        if (bot is null or { Status: CookBotStatus.Disabled })
        {
            return TypedResults.NotFound();
        }

        if (bot.Status == CookBotStatus.Active)
        {
            // It works (again): the owner's page is older than its new token.
            return TypedResults.Problem(title: "bot_active", statusCode: StatusCodes.Status409Conflict);
        }

        var now = time.GetUtcNow();
        var before = new { bot_id = bot.BotId, username = bot.Username, status = "token_revoked" };
        bot.Status = CookBotStatus.Disabled;
        bot.CookChatAccess = false;
        bot.CookChatAccessAt = now;

        // The dead bot is in no group and may write to nobody; its successor starts from nothing.
        var groups = await db.TgGroups.IgnoreQueryFilters([TenantFilter.Name])
            .Where(group => group.CookBotId == bot.Id && group.CookId == id && group.BotRemovedAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(group => group.BotStatus, GroupBotStatus.Left).SetProperty(group => group.BotRemovedAt, now), cancellationToken);
        await db.CookCustomers.IgnoreQueryFilters([TenantFilter.Name])
            .Where(customer => customer.CookId == id && customer.CanMessage)
            .ExecuteUpdateAsync(set => set.SetProperty(customer => customer.CanMessage, false), cancellationToken);
        await db.WebhookChecks.Where(check => check.BotId == bot.BotId).ExecuteDeleteAsync(cancellationToken);

        db.AuditLog.Add(new AuditLogEntry
        {
            ActorType = AuditActorType.Owner,
            ActorUserId = user.GetUserId(),
            CookId = id,
            Action = "bot.unlink",
            Entity = "cook_bot",
            EntityId = bot.Id.ToString(CultureInfo.InvariantCulture),
            Before = JsonSerializer.Serialize(before),
            After = JsonSerializer.Serialize(new { status = "disabled", groups }),
            Reason = reason,
            CreatedAt = now,
        });

        // A cook with no owner yet creates the bot after the handover, with the button of that message.
        if (await alerts.CookOwnerAsync(id, cancellationToken) is { } owner)
        {
            await alerts.SendAsync(
                owner.TelegramUserId,
                owner.Language,
                "platform.bot_unlinked",
                await createBot.ForAsync(owner.TelegramUserId, id, owner.CookName, cancellationToken),
                id,
                cancellationToken,
                ("username", bot.Username));
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        afterCommit.Run();
        return TypedResults.NoContent();
    }
}
