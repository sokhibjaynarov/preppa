using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Auth;
using Oshpazim.Domain;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Orders;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Api.Admin;

/// <param name="BonusShare">Bonus-reached menus / menus (0 without menus): SPEC "Bonus chegarasiga yetish ulushi".</param>
public sealed record CookSharedAddressDto(
    long Id,
    string Name,
    bool Active,
    string? AddressText,
    string? ContactName,
    string? ContactPhone,
    long Orders,
    long Menus,
    long BonusReached,
    double BonusShare);

/// <summary>Personal addresses only as two numbers: the owner and support never see their names, texts or points.</summary>
public sealed record CookAddressesResponse(
    int Days,
    IReadOnlyList<CookSharedAddressDto> Shared,
    long PersonalCount,
    long PersonalOrders);

/// <summary>
/// The cook card's "Manzillar" tab (support reads too): the last 30 days by menu date, the same window as "Faollik".
/// </summary>
public static class AdminCookAddressEndpoints
{
    public static IEndpointRouteBuilder MapAdminCookAddressEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGroup("/api/admin").RequireAuthorization(Policies.Admin)
            .MapGet("cooks/{id:long}/addresses", GetAsync);
        return endpoints;
    }

    private static async Task<Results<Ok<CookAddressesResponse>, NotFound>> GetAsync(
        long id, ClaimsPrincipal user, PlatformStats stats, OshpazimDbContext db, CancellationToken cancellationToken)
    {
        if (!await db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).AnyAsync(cook => cook.Id == id, cancellationToken))
        {
            return TypedResults.NotFound();
        }

        var to = TashkentTime.Today(stats.Now);
        var from = to.AddDays(-(AdminCookEndpoints.ActivityDays - 1));
        var isOwner = PhoneMask.IsOwner(user);

        var addresses = db.Addresses.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking().Where(address => address.CookId == id);
        var menus = db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name]).Where(menu => menu.CookId == id && menu.Date >= from && menu.Date <= to);

        // Orders belong to their menu's date (SPEC "Metrikalar ta'riflari"); cancelled orders never count.
        var windowOrders =
            from order in db.Orders.IgnoreQueryFilters([TenantFilter.Name])
            join menu in menus on order.MenuId equals menu.Id
            where order.CookId == id && order.Status != OrderStatus.Cancelled
            select new { order.AddressId, order.MenuId };

        var orderCounts = await (
                from order in windowOrders
                group order by order.AddressId into byAddress
                select new { AddressId = byAddress.Key, Orders = (long)byAddress.Count(), Menus = (long)byAddress.Select(o => o.MenuId).Distinct().Count() })
            .ToDictionaryAsync(row => row.AddressId, cancellationToken);

        var bonusCounts = await (
                from application in db.BonusApplications.IgnoreQueryFilters([TenantFilter.Name])
                join menu in menus on application.MenuId equals menu.Id
                where application.CookId == id
                group application by application.AddressId into byAddress
                select new { AddressId = byAddress.Key, Reached = (long)byAddress.Select(a => a.MenuId).Distinct().Count() })
            .ToDictionaryAsync(row => row.AddressId, row => row.Reached, cancellationToken);

        var shared = await addresses.Where(address => address.Kind == AddressKind.Shared)
            .OrderBy(address => address.Name).ThenBy(address => address.Id)
            .Select(address => new { address.Id, address.Name, address.Active, address.AddressText, address.ContactName, address.ContactPhone })
            .ToListAsync(cancellationToken);

        var personalIds = addresses.Where(address => address.Kind == AddressKind.Personal);
        var personalCount = await personalIds.LongCountAsync(address => address.Active, cancellationToken);
        var personalOrders = await (
                from order in windowOrders
                join address in personalIds on order.AddressId equals address.Id
                select order)
            .LongCountAsync(cancellationToken);

        return TypedResults.Ok(new CookAddressesResponse(
            AdminCookEndpoints.ActivityDays,
            shared.Select(address =>
            {
                var counts = orderCounts.GetValueOrDefault(address.Id);
                var reached = bonusCounts.GetValueOrDefault(address.Id);
                return new CookSharedAddressDto(
                    address.Id, address.Name, address.Active, address.AddressText, address.ContactName,
                    PhoneMask.ForViewer(address.ContactPhone, isOwner),
                    counts?.Orders ?? 0, counts?.Menus ?? 0, reached,
                    counts is { Menus: > 0 } ? (double)reached / counts.Menus : 0);
            }).ToList(),
            personalCount,
            personalOrders));
    }
}
