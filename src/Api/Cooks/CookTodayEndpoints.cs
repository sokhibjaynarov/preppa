using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Auth;
using Preppa.Domain;
using Preppa.Domain.Cooks;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;
using Preppa.Infrastructure.Images;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Telegram.Bots;

namespace Preppa.Api.Cooks;

/// <summary>A shared address with today's live orders.</summary>
public sealed record AddressProgress(long AddressId, string Name, int Orders);

/// <param name="Orders">Live (not cancelled) orders of today's menu.</param>
/// <param name="Total">Their total, whole so'm.</param>
/// <param name="Addresses">Shared addresses with orders, by name.</param>
/// <param name="PersonalOrders">Live orders delivered to personal addresses (counted, not named).</param>
/// <param name="Next">
/// Only when there is no menu for today: the nearest later (not cancelled) menu (the first of <c>Upcoming</c>), so "Bugun"
/// shows what is coming instead of "no menu today" while a menu for tomorrow is open. Null when there is none either.
/// </param>
/// <param name="Upcoming">"Kelgusi menyular": every later (not cancelled) menu by date, with or without a menu for today.</param>
/// <param name="StillOpen">
/// Earlier days' menus still open: a deadline extended past midnight keeps yesterday's menu taking orders until it closes.
/// </param>
public sealed record TodayResponse(
    DateOnly Date, MenuResponse? Menu, int Orders, long Total, List<AddressProgress> Addresses, int PersonalOrders, UpcomingMenu? Next = null)
{
    public List<UpcomingMenu> Upcoming { get; init; } = [];

    public List<UpcomingMenu> StillOpen { get; init; } = [];

    /// <summary>Live pickup orders (19-qadam): no address.</summary>
    public int PickupOrders { get; init; }

    /// <summary>Live taxi orders (the cook calls a taxi for them).</summary>
    public int TaxiOrders { get; init; }
}

/// <summary>The nearest upcoming menu on "Bugun": its day, state, deadline and the live orders so far.</summary>
public sealed record UpcomingMenu(long Id, DateOnly Date, MenuStatus Status, DateTimeOffset DeadlineAt, DateTimeOffset? PublishAt, int Orders, long Total);

/// <summary>The "boshlash" checklist: what a new cook still has to set up.</summary>
/// <param name="BotReady">The cook's bot exists, is active and its profile is set up.</param>
/// <param name="MainMiniApp">The bot's Main Mini App is turned on in BotFather (one-tap group button).</param>
/// <param name="GroupLinkCreated">The cook has asked for the "add the bot to a group" link.</param>
/// <param name="Groups">Groups the bot is still in.</param>
/// <param name="DeliveryConfigured">The cook saved the delivery terms on purpose (19-qadam; the migrated default does not count).</param>
public sealed record StartChecklistResponse(
    bool BotReady, string? BotUsername, bool MainMiniApp, bool GroupLinkCreated, int Groups, int Addresses, int Dishes, bool MenuCreated,
    bool DeliveryConfigured);

/// <summary>
/// The cook's home screen (SPEC "Oshpaz paneli" 2): today's menu (Asia/Tashkent date), order count and total, the shared
/// addresses with orders (personal, pickup and taxi orders counted); plus the start checklist for a new cook (step 5 decision 1).
/// </summary>
public static class CookTodayEndpoints
{
    private static readonly GroupBotStatus[] ActiveGroups = [GroupBotStatus.Member, GroupBotStatus.Administrator];

    public static IEndpointRouteBuilder MapCookTodayEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/cook").RequireCookTenant();
        group.MapGet("today", TodayAsync);
        group.MapGet("start", async (ClaimsPrincipal user, PreppaDbContext db, CancellationToken cancellationToken) =>
        {
            var bot = await db.CookBots.AsNoTracking().Linked()
                .Select(row => new { row.Username, row.Status, row.ProfileSyncedAt, row.HasMainWebApp })
                .FirstOrDefaultAsync(cancellationToken);
            return TypedResults.Ok(new StartChecklistResponse(
                BotReady: bot is { Status: CookBotStatus.Active, ProfileSyncedAt: not null },
                BotUsername: bot?.Username,
                MainMiniApp: bot?.HasMainWebApp == true,
                GroupLinkCreated: await db.GroupLinkTokens.AnyAsync(token => token.RevokedAt == null, cancellationToken),
                Groups: await db.TgGroups.CountAsync(row => ActiveGroups.Contains(row.BotStatus), cancellationToken),
                Addresses: await CookAddressEndpoints.Shared(db).CountAsync(address => address.Active, cancellationToken),
                Dishes: await db.Dishes.CountAsync(dish => !dish.Archived, cancellationToken),
                MenuCreated: await db.DailyMenus.AnyAsync(menu => menu.Status != MenuStatus.Cancelled, cancellationToken),
                DeliveryConfigured: await db.DeliveryTerms.AnyAsync(terms => terms.ConfiguredAt != null, cancellationToken)));
        });
        return endpoints;
    }

    /// <summary>How many later menus "Bugun" lists at most.</summary>
    internal const int MaxUpcoming = 14;

    private static async Task<Microsoft.AspNetCore.Http.HttpResults.Ok<TodayResponse>> TodayAsync(
        PreppaDbContext db, ImageUrls urls, TimeProvider time, CancellationToken cancellationToken)
    {
        var today = TashkentTime.Today(time.GetUtcNow());
        var (upcoming, stillOpen) = await OtherDaysAsync(db, today, cancellationToken);
        var menuId = await db.DailyMenus
            .Where(menu => menu.Date == today && menu.Status != MenuStatus.Cancelled)
            .Select(menu => (long?)menu.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (menuId is not long id)
        {
            return TypedResults.Ok(new TodayResponse(today, null, 0, 0, [], 0, upcoming.FirstOrDefault())
            {
                Upcoming = upcoming,
                StillOpen = stillOpen,
            });
        }

        var menu = await CookMenuEndpoints.LoadAsync(db, id, urls, cancellationToken);
        var byAddress = await db.Orders
            .Where(order => order.MenuId == id && order.Status != OrderStatus.Cancelled)
            .GroupBy(order => new { order.AddressId, order.Fulfillment })
            .Select(group => new { group.Key.AddressId, group.Key.Fulfillment, Orders = group.Count(), Total = group.Sum(order => order.Total) })
            .ToListAsync(cancellationToken);
        var addressIds = byAddress.Where(row => row.AddressId != null).Select(row => row.AddressId!.Value).Distinct().ToList();
        var names = await CookAddressEndpoints.Shared(db).Where(address => addressIds.Contains(address.Id))
            .ToDictionaryAsync(address => address.Id, address => address.Name, cancellationToken);

        var addresses = byAddress
            .Where(row => row.AddressId is long addressId && names.ContainsKey(addressId))
            .GroupBy(row => row.AddressId!.Value)
            .OrderBy(group => names[group.Key])
            .Select(group => new AddressProgress(group.Key, names[group.Key], group.Sum(row => row.Orders)))
            .ToList();

        return TypedResults.Ok(new TodayResponse(
            today, menu, byAddress.Sum(row => row.Orders), byAddress.Sum(row => row.Total), addresses,
            byAddress.Where(row => row.AddressId is long addressId && !names.ContainsKey(addressId)).Sum(row => row.Orders))
        {
            Upcoming = upcoming,
            StillOpen = stillOpen,
            PickupOrders = byAddress.Where(row => row.Fulfillment == OrderFulfillment.Pickup).Sum(row => row.Orders),
            TaxiOrders = byAddress.Where(row => row.Fulfillment == OrderFulfillment.Taxi).Sum(row => row.Orders),
        });
    }

    /// <summary>
    /// The later (not cancelled) menus by date, and the earlier days' menus still open (a deadline extended past midnight
    /// keeps one open until the deadline job closes it), each with its live orders and total: two queries in all.
    /// </summary>
    private static async Task<(List<UpcomingMenu> Upcoming, List<UpcomingMenu> StillOpen)> OtherDaysAsync(
        PreppaDbContext db, DateOnly today, CancellationToken cancellationToken)
    {
        var menus = await db.DailyMenus
            .Where(menu => (menu.Date > today && menu.Status != MenuStatus.Cancelled) || (menu.Date < today && menu.Status == MenuStatus.Open))
            .OrderBy(menu => menu.Date).ThenBy(menu => menu.Id)
            .Take(MaxUpcoming)
            .Select(menu => new { menu.Id, menu.Date, menu.Status, menu.DeadlineAt, menu.PublishAt })
            .ToListAsync(cancellationToken);
        if (menus.Count == 0)
        {
            return ([], []);
        }

        var ids = menus.Select(menu => menu.Id).ToList();
        var orders = await db.Orders
            .Where(order => ids.Contains(order.MenuId) && order.Status != OrderStatus.Cancelled)
            .GroupBy(order => order.MenuId)
            .Select(group => new { MenuId = group.Key, Orders = group.Count(), Total = group.Sum(order => order.Total) })
            .ToDictionaryAsync(row => row.MenuId, cancellationToken);
        var rows = menus.Select(menu => new UpcomingMenu(
                menu.Id, menu.Date, menu.Status, menu.DeadlineAt, menu.PublishAt,
                orders.TryGetValue(menu.Id, out var sum) ? sum.Orders : 0,
                orders.TryGetValue(menu.Id, out var total) ? total.Total : 0))
            .ToList();
        return ([.. rows.Where(row => row.Date > today)], [.. rows.Where(row => row.Date < today)]);
    }
}
