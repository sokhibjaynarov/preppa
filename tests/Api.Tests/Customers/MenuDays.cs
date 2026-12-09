using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Domain;
using Oshpazim.Domain.Menus;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Tests.Customers;

/// <summary>Menus of other days for a <see cref="CustomerWorld"/>: rows inserted with no tenant, each with Plov on it.</summary>
internal static class MenuDays
{
    private static CancellationToken Ct => CustomerApi.Ct;

    /// <summary>The Tashkent date <paramref name="days"/> after today (real clock).</summary>
    public static DateOnly Day(int days) => TashkentTime.Today(DateTimeOffset.UtcNow).AddDays(days);

    /// <summary>A Tashkent wall-clock instant on <paramref name="date"/>.</summary>
    public static DateTimeOffset At(DateOnly date, int hour, int minute = 0) =>
        TashkentTime.At(date, new TimeOnly(hour, minute));

    /// <summary>A menu of <paramref name="date"/> (default deadline: 11:00 that day) with Plov on it; returns (menu id, Plov item id).</summary>
    public static async Task<(long MenuId, long PlovItemId)> AddAsync(
        IServiceProvider services, CustomerWorld world, DateOnly date, MenuStatus status, DateTimeOffset? deadline = null)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        var menu = new DailyMenu { CookId = world.Cook.CookId, Date = date, DeadlineAt = deadline ?? At(date, 11), Status = status };
        db.DailyMenus.Add(menu);
        await db.SaveChangesAsync(Ct);
        var item = new DailyMenuItem { CookId = world.Cook.CookId, MenuId = menu.Id, DishId = world.PlovDishId, Price = 30_000 };
        db.DailyMenuItems.Add(item);
        await db.SaveChangesAsync(Ct);
        return (menu.Id, item.Id);
    }

    public static async Task SetStatusAsync(IServiceProvider services, long menuId, MenuStatus status)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().DailyMenus.IgnoreQueryFilters()
            .Where(menu => menu.Id == menuId).ExecuteUpdateAsync(set => set.SetProperty(menu => menu.Status, status), Ct);
    }

    public static async Task SetDeadlineAsync(IServiceProvider services, long menuId, DateTimeOffset deadline)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().DailyMenus.IgnoreQueryFilters()
            .Where(menu => menu.Id == menuId).ExecuteUpdateAsync(set => set.SetProperty(menu => menu.DeadlineAt, deadline), Ct);
    }
}
