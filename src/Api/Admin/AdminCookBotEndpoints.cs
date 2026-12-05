using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Auth;
using Oshpazim.Api.Telegram;
using Oshpazim.Api.Telegram.Platform;
using Oshpazim.Api.Telegram.Provisioning;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Platform;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using Oshpazim.Infrastructure.Telegram.Bots;

namespace Oshpazim.Api.Admin;

public sealed record BotSetupStepDto(BotSetupStepKind Kind, bool Done, string? LastError);

public sealed record CookBotDto(
    string Username,
    CookBotStatus Status,
    bool? HasMainWebApp,
    IReadOnlyList<BotSetupStepDto> SetupSteps,
    WebhookCheckDto? Webhook);

public sealed record GroupLastPostDto(MenuPostStatus Status, DateTimeOffset? PostedAt, string? Error);

/// <param name="AddressCount">Shared addresses linked to the group; never their names (personal addresses never appear).</param>
public sealed record CookGroupDto(
    long Id,
    string Title,
    int? MemberCount,
    GroupBotStatus BotStatus,
    DateTimeOffset? BotRemovedAt,
    DateTimeOffset LinkedAt,
    int AddressCount,
    GroupLastPostDto? LastPost);

/// <param name="Bot">Null while the cook has no bot yet.</param>
public sealed record CookBotResponse(CookBotDto? Bot, IReadOnlyList<CookGroupDto> Groups);

/// <summary>
/// The cook card's "Bot va guruhlar" tab: the bot's set-up and last webhook check, the linked groups with their last
/// menu post (support reads too), and the owner's "Tokenni yangilash". The token and the webhook secret never leave
/// the database.
/// </summary>
public static class AdminCookBotEndpoints
{
    private static readonly string[] Filters = [TenantFilter.Name];

    public static IEndpointRouteBuilder MapAdminCookBotEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/admin").RequireAuthorization(Policies.Admin);
        group.MapGet("cooks/{id:long}/bot", GetAsync);
        group.MapPost("cooks/{id:long}/bot/refresh-token", RefreshTokenAsync).RequireAuthorization(Policies.Owner);
        return endpoints;
    }

    private static async Task<Results<Ok<CookBotResponse>, NotFound>> GetAsync(
        long id, OshpazimDbContext db, CancellationToken cancellationToken)
    {
        if (!await db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).AnyAsync(cook => cook.Id == id, cancellationToken))
        {
            return TypedResults.NotFound();
        }

        var bot = await db.CookBots.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .Where(row => row.CookId == id)
            .Select(row => new { row.Id, row.BotId, row.Username, row.Status, row.HasMainWebApp })
            .SingleOrDefaultAsync(cancellationToken);
        if (bot is null)
        {
            return TypedResults.Ok(new CookBotResponse(null, []));
        }

        var steps = (await db.CookBotSetupSteps.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
                .Where(step => step.CookBotId == bot.Id)
                .Select(step => new { step.Kind, Done = step.DoneAt != null, step.LastError })
                .ToListAsync(cancellationToken))
            .OrderBy(step => step.Kind)
            .Select(step => new BotSetupStepDto(step.Kind, step.Done, step.LastError))
            .ToList();
        var webhook = await db.WebhookChecks.AsNoTracking().SingleOrDefaultAsync(check => check.BotId == bot.BotId, cancellationToken);

        var groups = await db.TgGroups.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .Where(row => row.CookId == id && row.CookBotId == bot.Id)
            .OrderBy(row => row.Title).ThenBy(row => row.Id)
            .Select(row => new
            {
                row.Id,
                row.Title,
                row.MemberCount,
                row.BotStatus,
                row.BotRemovedAt,
                row.LinkedAt,
                AddressCount = db.GroupAddresses.IgnoreQueryFilters(Filters).Count(link => link.GroupId == row.Id && link.CookId == id),
                LastPost = db.MenuPosts.IgnoreQueryFilters(Filters)
                    .Where(post => post.GroupId == row.Id && post.CookId == id)
                    .OrderByDescending(post => post.Id)
                    .Select(post => new GroupLastPostDto(post.Status, post.PostedAt, post.Error))
                    .FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);

        return TypedResults.Ok(new CookBotResponse(
            new CookBotDto(bot.Username, bot.Status, bot.HasMainWebApp, steps, webhook is null ? null : WebhookCheckDto.From(webhook)),
            [.. groups.Select(row => new CookGroupDto(
                row.Id, row.Title, row.MemberCount, row.BotStatus, row.BotRemovedAt, row.LinkedAt, row.AddressCount, row.LastPost))]));
    }

    private static async Task<Results<Accepted, NotFound, ProblemHttpResult>> RefreshTokenAsync(
        long id,
        ClaimsPrincipal user,
        OshpazimDbContext db,
        BotSetup setup,
        BotTokenRefresher refresher,
        AfterCommit afterCommit,
        CancellationToken cancellationToken)
    {
        var botId = await db.CookBots.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .Where(row => row.CookId == id)
            .Select(row => (long?)row.BotId)
            .SingleOrDefaultAsync(cancellationToken);
        if (botId is not { } telegramBotId)
        {
            return TypedResults.NotFound();
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await setup.LockAsync(telegramBotId, cancellationToken);
        var bot = await db.CookBots.IgnoreQueryFilters([TenantFilter.Name])
            .SingleOrDefaultAsync(row => row.BotId == telegramBotId, cancellationToken);
        if (bot is null)
        {
            return TypedResults.NotFound();
        }

        try
        {
            if (!await refresher.RefreshAsync(bot, null, cancellationToken))
            {
                return TelegramFailure();
            }
        }
        catch (BotCallFailedException)
        {
            return TelegramFailure();
        }

        db.AuditLog.Add(new AuditLogEntry
        {
            ActorType = AuditActorType.Owner,
            ActorUserId = user.GetUserId(),
            CookId = id,
            Action = "bot.token_refresh",
            Entity = "cook_bot",
            EntityId = bot.Id.ToString(CultureInfo.InvariantCulture),
            After = JsonSerializer.Serialize(new { bot_id = bot.BotId, username = bot.Username }),
        });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        afterCommit.Run();
        return TypedResults.Accepted((string?)null);
    }

    private static ProblemHttpResult TelegramFailure() =>
        TypedResults.Problem(
            title: "Telegram did not give the bot's token.",
            statusCode: StatusCodes.Status502BadGateway);
}
