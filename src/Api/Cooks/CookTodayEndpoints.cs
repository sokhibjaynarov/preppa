using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Auth;
using Oshpazim.Domain;
using Oshpazim.Domain.Bonuses;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Orders;
using Oshpazim.Infrastructure.Images;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Cooks;

/// <param name="Reached">The office has at least <paramref name="Threshold"/> live orders today (final only at the deadline).</param>
public sealed record BonusProgress(long RuleId, BonusType Type, int Threshold, bool Reached, int Remaining, string? GiftText, int? DiscountPercent);

public sealed record OfficeProgress(long OfficeId, string Name, int Orders, List<BonusProgress> Bonuses);

/// <param name="Orders">Live (not cancelled) orders of today's menu.</param>
/// <param name="Total">Their total, whole so'm.</param>
public sealed record TodayResponse(DateOnly Date, MenuResponse? Menu, int Orders, long Total, List<OfficeProgress> Offices);

/// <summary>The "boshlash" checklist: what a new cook still has to set up.</summary>
/// <param name="BotReady">The cook's bot exists, is active and its profile is set up.</param>
/// <param name="MainMiniApp">The bot's Main Mini App is turned on in BotFather (one-tap group button).</param>
/// <param name="GroupLinkCreated">The cook has asked for the "add the bot to a group" link.</param>
/// <param name="Groups">Groups the bot is still in.</param>
public sealed record StartChecklistResponse(
    bool BotReady, string? BotUsername, bool MainMiniApp, bool GroupLinkCreated, int Groups, int Offices, int Dishes, bool MenuCreated);

/// <summary>
/// The cook's home screen (SPEC "Oshpaz paneli" 2): today's menu (Asia/Tashkent date), order count and total, and the
/// bonus progress of every office with orders; plus the start checklist for a new cook (step 5 decision 1).
/// </summary>
public static class CookTodayEndpoints
{
    private static readonly GroupBotStatus[] ActiveGroups = [GroupBotStatus.Member, GroupBotStatus.Administrator];

    public static IEndpointRouteBuilder MapCookTodayEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/cook").RequireCookTenant();
        group.MapGet("today", TodayAsync);
        group.MapGet("start", async (OshpazimDbContext db, CancellationToken cancellationToken) =>
        {
            var bot = await db.CookBots.AsNoTracking()
                .Select(row => new { row.Username, row.Status, row.ProfileSyncedAt, row.HasMainWebApp })
                .FirstOrDefaultAsync(cancellationToken);
            return TypedResults.Ok(new StartChecklistResponse(
                BotReady: bot is { Status: CookBotStatus.Active, ProfileSyncedAt: not null },
                BotUsername: bot?.Username,
                MainMiniApp: bot?.HasMainWebApp == true,
                GroupLinkCreated: await db.GroupLinkTokens.AnyAsync(token => token.RevokedAt == null, cancellationToken),
                Groups: await db.TgGroups.CountAsync(row => ActiveGroups.Contains(row.BotStatus), cancellationToken),
                Offices: await db.Offices.CountAsync(office => office.Active, cancellationToken),
                Dishes: await db.Dishes.CountAsync(dish => !dish.Archived, cancellationToken),
                MenuCreated: await db.DailyMenus.AnyAsync(menu => menu.Status != MenuStatus.Cancelled, cancellationToken)));
        });
        return endpoints;
    }

    private static async Task<Microsoft.AspNetCore.Http.HttpResults.Ok<TodayResponse>> TodayAsync(
        OshpazimDbContext db, ImageUrls urls, TimeProvider time, CancellationToken cancellationToken)
    {
        var today = TashkentTime.Today(time.GetUtcNow());
        var menuId = await db.DailyMenus
            .Where(menu => menu.Date == today && menu.Status != MenuStatus.Cancelled)
            .Select(menu => (long?)menu.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (menuId is not long id)
        {
            return TypedResults.Ok(new TodayResponse(today, null, 0, 0, []));
        }

        var menu = await CookMenuEndpoints.LoadAsync(db, id, urls, cancellationToken);
        var byOffice = await db.Orders
            .Where(order => order.MenuId == id && order.Status != OrderStatus.Cancelled)
            .GroupBy(order => order.OfficeId)
            .Select(group => new { OfficeId = group.Key, Orders = group.Count(), Total = group.Sum(order => order.Total) })
            .ToListAsync(cancellationToken);
        var officeIds = byOffice.Select(row => row.OfficeId).ToList();
        var names = await db.Offices.Where(office => officeIds.Contains(office.Id))
            .ToDictionaryAsync(office => office.Id, office => office.Name, cancellationToken);
        var rules = await db.BonusRules.AsNoTracking().Where(rule => rule.Active).ToListAsync(cancellationToken);

        var offices = byOffice
            .OrderBy(row => names[row.OfficeId])
            .Select(row => new OfficeProgress(
                row.OfficeId,
                names[row.OfficeId],
                row.Orders,
                rules.Where(rule => rule.OfficeId is null || rule.OfficeId == row.OfficeId)
                    .OrderBy(rule => rule.Type).ThenBy(rule => rule.Threshold)
                    .Select(rule =>
                    {
                        var view = CookOfficeEndpoints.ToResponse(rule);
                        return new BonusProgress(
                            rule.Id, rule.Type, rule.Threshold, row.Orders >= rule.Threshold, Math.Max(0, rule.Threshold - row.Orders),
                            view.GiftText, view.DiscountPercent);
                    })
                    .ToList()))
            .ToList();

        return TypedResults.Ok(new TodayResponse(today, menu, byOffice.Sum(row => row.Orders), byOffice.Sum(row => row.Total), offices));
    }
}
