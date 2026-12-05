using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Admin;
using Oshpazim.Api.Auth;
using Oshpazim.Api.Tests.Seed;
using Oshpazim.Domain;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Orders;
using Oshpazim.Domain.Platform;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Api.Tests.Owner;

/// <summary>One order of a seeded menu: its address, total, dish and quantity; cancelled orders never count.</summary>
/// <param name="Personal">To a personal address of the order's customer, named <paramref name="Address"/> (step 9).</param>
public sealed record SeedOrder(string Address, long Total, string Dish = "Osh", int Qty = 1, bool Cancelled = false, bool Personal = false);

/// <summary>
/// Cooks, menus and orders on given dates straight into the database, then the stats view refreshed: for the
/// admin panel, the owner bot and the nightly report. Every cook works all week by default, so the real weekday the
/// tests run on never matters.
/// </summary>
public static class StatsSeed
{
    public static readonly int[] EveryDay = [1, 2, 3, 4, 5, 6, 7];

    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The Tashkent date of the real clock (the shared test host runs on it).</summary>
    public static DateOnly Today => TashkentTime.Today(DateTimeOffset.UtcNow);

    public static async Task<SeededCook> CookAsync(
        IServiceProvider services,
        string? name = null,
        CookStatus status = CookStatus.Trial,
        int[]? workDays = null,
        int registeredDaysAgo = 30,
        DateTimeOffset? trialEndsAt = null,
        string? phone = null,
        string? district = null,
        string? source = null,
        long? planId = null)
    {
        var cook = await ApiSeed.SeedCookAsync(services);
        await WithDbAsync(services, db => db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
            .Where(row => row.Id == cook.CookId)
            .ExecuteUpdateAsync(set => set
                .SetProperty(row => row.DisplayName, name ?? "Oshpaz " + cook.CookId)
                .SetProperty(row => row.Status, status)
                .SetProperty(row => row.WorkDays, workDays ?? EveryDay)
                .SetProperty(row => row.CreatedAt, DateTimeOffset.UtcNow.AddDays(-registeredDaysAgo))
                .SetProperty(row => row.TrialEndsAt, trialEndsAt)
                .SetProperty(row => row.Phone, phone)
                .SetProperty(row => row.District, district)
                .SetProperty(row => row.Source, source)
                .SetProperty(row => row.PlanId, planId), Ct));
        return cook;
    }

    /// <summary>A menu on <paramref name="date"/> with its orders, each from a new customer; returns the menu id.</summary>
    public static async Task<long> MenuAsync(
        IServiceProvider services, long cookId, DateOnly date, MenuStatus status = MenuStatus.Closed, params SeedOrder[] orders)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        var menu = new DailyMenu
        {
            CookId = cookId,
            Date = date,
            DeadlineAt = TashkentTime.At(date, new TimeOnly(10, 30)),
            Status = status,
        };
        db.DailyMenus.Add(menu);
        await db.SaveChangesAsync(Ct);

        var addresses = new Dictionary<string, Address>();
        var items = new Dictionary<string, DailyMenuItem>();
        foreach (var seed in orders)
        {
            Address? address = null;
            if (!seed.Personal && !addresses.TryGetValue(seed.Address, out address))
            {
                address = await db.Addresses.IgnoreQueryFilters([TenantFilter.Name])
                    .FirstOrDefaultAsync(row => row.CookId == cookId && row.Name == seed.Address, Ct)
                    ?? new Address { CookId = cookId, Name = seed.Address, Lat = 41.3111, Lng = 69.2797, DeliveryFee = 0 };
                if (address.Id == 0)
                {
                    db.Addresses.Add(address);
                    await db.SaveChangesAsync(Ct);
                }

                addresses[seed.Address] = address;
            }

            if (!items.TryGetValue(seed.Dish, out var item))
            {
                var dish = await db.Dishes.IgnoreQueryFilters([TenantFilter.Name])
                    .FirstOrDefaultAsync(row => row.CookId == cookId && row.Name == seed.Dish, Ct)
                    ?? new Dish { CookId = cookId, Name = seed.Dish, Price = 30_000, Category = DishCategory.SecondCourse };
                item = new DailyMenuItem { CookId = cookId, MenuId = menu.Id, DishId = dish.Id, Price = 30_000 };
                if (dish.Id == 0)
                {
                    db.Dishes.Add(dish);
                    await db.SaveChangesAsync(Ct);
                    item.DishId = dish.Id;
                }

                items[seed.Dish] = item;
                db.DailyMenuItems.Add(item);
            }

            var customer = new User { TelegramUserId = ApiSeed.NextTelegramId(), FirstName = "Mijoz" };
            var profile = new CookCustomer { CookId = cookId, User = customer, DefaultAddressId = address?.Id };
            db.CookCustomers.Add(profile);
            await db.SaveChangesAsync(Ct);
            if (seed.Personal)
            {
                address = new Address
                {
                    CookId = cookId, Kind = AddressKind.Personal, CookCustomerId = profile.Id, Name = seed.Address,
                    AddressText = seed.Address + " ko'chasi", Lat = 41.2875, Lng = 69.2041,
                };
                db.Addresses.Add(address);
                await db.SaveChangesAsync(Ct);
            }

            var order = new Order
            {
                CookId = cookId,
                MenuId = menu.Id,
                CookCustomerId = profile.Id,
                AddressId = address!.Id,
                AddressSnapshot = AddressSnapshot.From(address).ToJson(),
                Status = seed.Cancelled ? OrderStatus.Cancelled : OrderStatus.Preparing,
                Subtotal = seed.Total,
                Total = seed.Total,
                PaymentMethod = OrderPaymentMethod.Cash,
                CreatedBy = customer.Id,
                ClientRequestId = Guid.NewGuid(),
            };
            db.Orders.Add(order);
            await db.SaveChangesAsync(Ct);
            db.OrderItems.Add(new OrderItem
            {
                CookId = cookId, OrderId = order.Id, MenuItemId = item.Id, Qty = seed.Qty, UnitPrice = seed.Total / seed.Qty, LineTotal = seed.Total,
            });
            await db.SaveChangesAsync(Ct);
        }

        return menu.Id;
    }

    public static async Task RefreshAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<PlatformStats>().RefreshAsync(Ct);
    }

    /// <summary>
    /// An admin for API calls only: no Telegram id, so the platform bot never alerts them (every owner with a Telegram
    /// id gets every owner alert, and the shared outbox would carry each one to every such test owner).
    /// </summary>
    public static async Task<SeededAdmin> SilentAdminAsync(IServiceProvider services, AdminRole role)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        var user = new User { TelegramUserId = null, FirstName = "Admin", Phone = ApiSeed.NextPhone() };
        db.Users.Add(user);
        await db.SaveChangesAsync(Ct);
        db.AdminUsers.Add(new AdminUser { UserId = user.Id, Role = role });
        await db.SaveChangesAsync(Ct);
        return new SeededAdmin(user.Id, ApiSeed.NextTelegramId());
    }

    public static string AdminToken(IServiceProvider services, SeededAdmin admin, AdminRole role) =>
        services.GetRequiredService<JwtIssuer>()
            .IssueAdmin(admin.UserId, admin.TelegramId, role == AdminRole.Owner ? Roles.Owner : Roles.Support).Token;

    public static async Task<string> AdminTokenAsync(IServiceProvider services, AdminRole role) =>
        AdminToken(services, await SilentAdminAsync(services, role), role);

    public static async Task<long> PlanAsync(IServiceProvider services, long monthlyPrice, long perOrderPrice)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        var plan = new Plan { Name = "Tarif " + Guid.NewGuid().ToString("N")[..6], MonthlyPrice = monthlyPrice, PerOrderPrice = perOrderPrice, TrialDays = 14 };
        db.Plans.Add(plan);
        await db.SaveChangesAsync(Ct);
        return plan.Id;
    }

    public static async Task WithDbAsync(IServiceProvider services, Func<OshpazimDbContext, Task> action)
    {
        await using var scope = services.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<OshpazimDbContext>());
    }

    public static async Task<T> WithDbAsync<T>(IServiceProvider services, Func<OshpazimDbContext, Task<T>> action)
    {
        await using var scope = services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<OshpazimDbContext>());
    }
}
