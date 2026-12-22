using Microsoft.EntityFrameworkCore;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;
using Preppa.Infrastructure.Menus;
using Preppa.Infrastructure.Orders;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Infrastructure.Tests.Orders;

/// <summary>Step 10 helpers: more menus for an <see cref="OrderSeed"/> cook (one per date), orders on them, and closing.</summary>
internal static class DebtSeed
{
    /// <summary>
    /// An open menu on <paramref name="date"/> (deadline 06:00 UTC that day) with salad 12 000 and plov 30 000. The cook's
    /// closed menus more than a week older are delivered: nobody changes their orders any more (<see cref="OrderChangeRules"/>).
    /// </summary>
    public static async Task<(long MenuId, long SaladItemId, long PlovItemId, DateTimeOffset DeadlineAt)> AddMenuAsync(
        PostgresFixture fixture, OrderSeed seed, DateOnly date, CancellationToken cancellationToken)
    {
        await using var db = fixture.CreateContext(cookId: null);
        await db.DailyMenus.IgnoreQueryFilters()
            .Where(old => old.CookId == seed.CookId && old.Status == MenuStatus.Closed && old.Date < date.AddDays(-OrderChangeRules.ChangeDays))
            .ExecuteUpdateAsync(set => set.SetProperty(old => old.Status, MenuStatus.Delivered), cancellationToken);
        var deadline = new DateTimeOffset(date.ToDateTime(new TimeOnly(6, 0)), TimeSpan.Zero);
        var menu = new DailyMenu { CookId = seed.CookId, Date = date, DeadlineAt = deadline, Status = MenuStatus.Open };
        db.DailyMenus.Add(menu);
        await db.SaveChangesAsync(cancellationToken);
        var dishes = db.Dishes.IgnoreQueryFilters().Where(dish => dish.CookId == seed.CookId).ToDictionary(dish => dish.Name, dish => dish.Id);
        var salad = new DailyMenuItem { CookId = seed.CookId, MenuId = menu.Id, DishId = dishes["Salat"], Price = 12_000 };
        var plov = new DailyMenuItem { CookId = seed.CookId, MenuId = menu.Id, DishId = dishes["Plov"], Price = 30_000 };
        db.AddRange(salad, plov);
        await db.SaveChangesAsync(cancellationToken);
        return (menu.Id, salad.Id, plov.Id, deadline);
    }

    public static async Task<Order> PlaceAsync(
        PostgresFixture fixture,
        OrderSeed seed,
        TimeProvider clock,
        long menuId,
        long customer,
        IReadOnlyList<OrderLine> lines,
        OrderPaymentMethod method,
        CancellationToken cancellationToken,
        long? addressId = null)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        var result = await new OrderPlacement(db, clock).PlaceAsync(
            new PlaceOrderRequest(Guid.NewGuid(), menuId, customer, addressId ?? seed.AddressId, lines, method, Comment: null, CreatedBy: seed.OwnerUserId),
            cancellationToken);
        Assert.Null(result.Error);
        return result.Order!;
    }

    /// <summary>Closes every due open menu of the cook (the deadline job's path).</summary>
    public static async Task CloseDueAsync(PostgresFixture fixture, OrderSeed seed, TimeProvider clock, CancellationToken cancellationToken)
    {
        while (true)
        {
            var tenant = new CookTenant();
            await using var db = fixture.CreateContext(tenant);
            if ((await new MenuCloser(db, tenant, clock).CloseNextDueAsync([], [seed.CookId], null, cancellationToken))?.Closed is null)
            {
                return;
            }
        }
    }
}
