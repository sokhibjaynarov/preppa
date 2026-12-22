using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Preppa.Domain.Analytics;
using Preppa.Domain.Cooks;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;
using Preppa.Infrastructure.Images;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Telegram.Bots;

namespace Preppa.Api.Admin;

public sealed record CookDetailResponse(
    long Id,
    string Name,
    string? Phone,
    string? District,
    CookStatus Status,
    long? PlanId,
    string? PlanName,
    DateTimeOffset? TrialEndsAt,
    string? Source,
    string? Notes,
    DateTimeOffset CreatedAt,
    string? PhotoUrl,
    string? TelegramUsername,
    string? BotUsername,
    DateTimeOffset? LastActivity,
    long Orders7Days,
    int ActiveStreak,
    long PlatformDebt,
    string? TelegramLink,
    bool HasOwner);

public sealed record ActivityDay(DateOnly Date, long Orders, long Gmv, bool MenuPublished, bool Active);

public sealed record ActivityMenu(long Id, DateOnly Date, MenuStatus Status, long Orders, long Gmv);

/// <param name="IsSet">A set (step 17), ranked as one row by its set id; a dish row counts what was sold alone.</param>
public sealed record TopDish(string Name, long Qty, long Revenue, bool IsSet = false);

/// <summary>"Faollik" tab: the last 30 days.</summary>
public sealed record CookActivityResponse(
    IReadOnlyList<ActivityDay> Days,
    IReadOnlyList<ActivityMenu> Menus,
    long Orders,
    long Gmv,
    long AverageCheck,
    long UniqueCustomers,
    IReadOnlyList<TopDish> TopDishes);

/// <summary>What the cook card reads: the "Umumiy" tab, which every edit answers with too, and "Faollik".</summary>
internal static class AdminCookCard
{
    public const int ActivityDays = 30;
    public const int TopDishesCount = 5;

    public static async Task<Results<Ok<CookDetailResponse>, NotFound>> GetAsync(
        long id, ClaimsPrincipal user, PlatformStats stats, PreppaDbContext db, ImageUrls urls, CancellationToken cancellationToken)
    {
        if ((await stats.CooksAsync(stats.Now, [id], cancellationToken)).SingleOrDefault() is not { } cook)
        {
            return TypedResults.NotFound();
        }

        // A left join: a cook made in the panel has no owner until it is handed over.
        var extra = await (
                from row in db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
                join owner in db.Users.IgnoreQueryFilters([TenantFilter.Name]) on row.OwnerUserId equals owner.Id into owners
                from owner in owners.DefaultIfEmpty()
                where row.Id == id
                select new { row.Notes, row.PhotoKey, Username = owner == null ? null : owner.Username })
            .AsNoTracking()
            .SingleAsync(cancellationToken);
        var botUsername = await db.CookBots.IgnoreQueryFilters([TenantFilter.Name]).Linked()
            .Where(bot => bot.CookId == id).Select(bot => bot.Username).FirstOrDefaultAsync(cancellationToken);

        return TypedResults.Ok(new CookDetailResponse(
            cook.Id,
            cook.Name,
            PhoneMask.ForViewer(cook.Phone, PhoneMask.IsOwner(user)),
            cook.District,
            cook.Status,
            cook.PlanId,
            cook.PlanName,
            cook.TrialEndsAt,
            cook.Source,
            extra.Notes,
            cook.CreatedAt,
            urls.For(extra.PhotoKey),
            extra.Username,
            botUsername,
            cook.LastActivity,
            cook.Orders7Days,
            cook.ActiveStreak,
            cook.PlatformDebt,
            TelegramLink(extra.Username, cook.Phone, PhoneMask.IsOwner(user)),
            cook.HasOwner));
    }

    /// <summary>
    /// "Telegram'da yozish": the owner's username link; without one only the owner (who sees the whole phone) gets a
    /// <c>t.me/+&lt;digits&gt;</c> link, so support never gets the hidden phone through the link.
    /// </summary>
    private static string? TelegramLink(string? username, string? phone, bool isOwner)
    {
        if (!string.IsNullOrWhiteSpace(username))
        {
            return "https://t.me/" + username.Trim().TrimStart('@');
        }

        if (!isOwner || phone is null)
        {
            return null;
        }

        var digits = new string(phone.Where(char.IsAsciiDigit).ToArray());
        return digits.Length == 0 ? null : "https://t.me/+" + digits;
    }

    public static async Task<Results<Ok<CookActivityResponse>, NotFound>> ActivityAsync(
        long id, PlatformStats stats, PreppaDbContext db, CancellationToken cancellationToken)
    {
        if (!await db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).AnyAsync(cook => cook.Id == id, cancellationToken))
        {
            return TypedResults.NotFound();
        }

        var now = stats.Now;
        var days = await stats.CookDaysAsync(id, now, ActivityDays, cancellationToken);
        var from = days[0].Date;
        var to = days[^1].Date;
        var byDate = days.ToDictionary(day => day.Date, day => day.Day);

        var menus = await db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name])
            .AsNoTracking()
            .Where(menu => menu.CookId == id && menu.Date >= from && menu.Date <= to)
            .OrderByDescending(menu => menu.Date)
            .ThenByDescending(menu => menu.Id)
            .Select(menu => new { menu.Id, menu.Date, menu.Status })
            .ToListAsync(cancellationToken);

        // Orders belong to their menu's date (SPEC "Metrikalar ta'riflari"); cancelled orders never count.
        var orders = db.Orders.IgnoreQueryFilters([TenantFilter.Name])
            .Where(order => order.CookId == id && order.Status != OrderStatus.Cancelled)
            .Join(
                db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name]).Where(menu => menu.CookId == id && menu.Date >= from && menu.Date <= to),
                order => order.MenuId,
                menu => menu.Id,
                (order, _) => order);
        var uniqueCustomers = await orders.Select(order => order.CookCustomerId).Distinct().LongCountAsync(cancellationToken);
        var topDishes = await (
                from item in db.OrderItems.IgnoreQueryFilters([TenantFilter.Name])
                join order in orders on item.OrderId equals order.Id
                join menuItem in db.DailyMenuItems.IgnoreQueryFilters([TenantFilter.Name]) on item.MenuItemId equals menuItem.Id
                join dish in db.Dishes.IgnoreQueryFilters([TenantFilter.Name]) on menuItem.DishId equals (long?)dish.Id into dishes
                from dish in dishes.DefaultIfEmpty()
                join set in db.DishSets.IgnoreQueryFilters([TenantFilter.Name]) on menuItem.SetId equals (long?)set.Id into sets
                from set in sets.DefaultIfEmpty()
                where item.CookId == id
                group item by new { menuItem.DishId, menuItem.SetId, Name = dish != null ? dish.Name : set!.Name } into dishGroup
                select new
                {
                    dishGroup.Key.Name, IsSet = dishGroup.Key.SetId != null, Qty = dishGroup.Sum(item => (long)item.Qty), Revenue = dishGroup.Sum(item => item.LineTotal),
                })
            .OrderByDescending(dish => dish.Qty)
            .ThenBy(dish => dish.Name)
            .Take(TopDishesCount)
            .ToListAsync(cancellationToken);

        var totalOrders = days.Sum(day => day.Day.Orders);
        var totalGmv = days.Sum(day => day.Day.Gmv);
        return TypedResults.Ok(new CookActivityResponse(
            days.Select(day => new ActivityDay(day.Date, day.Day.Orders, day.Day.Gmv, day.Day.MenuPublished, day.Day.Active)).ToList(),
            menus.Select(menu =>
            {
                var day = menu.Status is MenuStatus.Open or MenuStatus.Closed or MenuStatus.Delivered
                    ? byDate.GetValueOrDefault(menu.Date)
                    : default;
                return new ActivityMenu(menu.Id, menu.Date, menu.Status, day.Orders, day.Gmv);
            }).ToList(),
            totalOrders,
            totalGmv,
            CookMetrics.AverageCheck(totalGmv, totalOrders),
            uniqueCustomers,
            topDishes.Select(dish => new TopDish(dish.Name, dish.Qty, dish.Revenue, dish.IsSet)).ToList()));
    }
}
