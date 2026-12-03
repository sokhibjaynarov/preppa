using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Orders;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Telegram;

namespace Oshpazim.Api.Tests.Seed;

public sealed record SeededCook(long CookId, long OwnerUserId, long OwnerTelegramId, long BotId, string BotToken);

public sealed record SeededAdmin(long UserId, long TelegramId);

public sealed record SeededCookData(long MenuId, long OrderId, long CookCustomerId);

/// <summary>
/// Rows for API tests, inserted through a context with no tenant. Telegram ids, bot ids and tokens are unique
/// per call, so tests can seed into the shared database in parallel.
/// </summary>
public static class ApiSeed
{
    private static long _nextTelegramId = 7_000_000;
    private static long _nextBotId = 8_000_000;

    public static long NextTelegramId() => Interlocked.Increment(ref _nextTelegramId);

    /// <summary>A Telegram-shaped token (<c>&lt;bot id&gt;:&lt;secret&gt;</c>) unique to one bot.</summary>
    public static string NewBotToken(long botId) => $"{botId}:{Guid.NewGuid():N}";

    public static async Task<SeededCook> SeedCookAsync(
        IServiceProvider services,
        string? botToken = null,
        CookBotStatus status = CookBotStatus.Active)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        var protector = scope.ServiceProvider.GetRequiredService<IBotTokenProtector>();

        var botId = Interlocked.Increment(ref _nextBotId);
        var token = botToken ?? NewBotToken(botId);
        var telegramId = NextTelegramId();

        var owner = new User { TelegramUserId = telegramId, FirstName = "Owner" };
        var cook = new Cook { DisplayName = "Cook " + botId, Owner = owner };
        db.Add(cook);
        await db.SaveChangesAsync();

        db.CookBots.Add(new CookBot
        {
            CookId = cook.Id,
            BotId = botId,
            Username = $"cook_{botId}_bot",
            TokenEncrypted = protector.Protect(botId, token),
            WebhookSecret = Guid.NewGuid().ToString("N"),
            Status = status,
        });
        await db.SaveChangesAsync();

        return new SeededCook(cook.Id, owner.Id, telegramId, botId, token);
    }

    /// <summary>A user with an <c>admin_users</c> row of the given role.</summary>
    public static async Task<SeededAdmin> SeedAdminAsync(IServiceProvider services, AdminRole role)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();

        var telegramId = NextTelegramId();
        var user = new User { TelegramUserId = telegramId, FirstName = "Admin" };
        db.AdminUsers.Add(new AdminUser { User = user, Role = role });
        await db.SaveChangesAsync();

        return new SeededAdmin(user.Id, telegramId);
    }

    /// <summary>One menu, one office, one customer profile and one order of the cook.</summary>
    public static async Task<SeededCookData> SeedCookDataAsync(IServiceProvider services, long cookId)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();

        var customer = new User { TelegramUserId = NextTelegramId(), FirstName = "Customer" };
        var office = new Office { CookId = cookId, Name = "Office " + Guid.NewGuid().ToString("N"), DeliveryFee = 5_000 };
        var menu = new DailyMenu
        {
            CookId = cookId,
            Date = new DateOnly(2026, 12, 3),
            DeadlineAt = new DateTimeOffset(2026, 12, 3, 5, 30, 0, TimeSpan.Zero),
            Status = MenuStatus.Open,
        };
        db.AddRange(customer, office, menu);
        await db.SaveChangesAsync();

        var profile = new CookCustomer { CookId = cookId, UserId = customer.Id, OfficeId = office.Id };
        db.Add(profile);
        await db.SaveChangesAsync();

        var order = new Order
        {
            CookId = cookId,
            MenuId = menu.Id,
            CookCustomerId = profile.Id,
            OfficeId = office.Id,
            Subtotal = 30_000,
            DeliveryFee = 5_000,
            Discount = 0,
            Total = 35_000,
            PaymentMethod = OrderPaymentMethod.Cash,
            CreatedBy = customer.Id,
            ClientRequestId = Guid.NewGuid(),
        };
        db.Add(order);
        await db.SaveChangesAsync();

        return new SeededCookData(menu.Id, order.Id, profile.Id);
    }

    /// <summary>A pending invoice of the cook.</summary>
    public static async Task<long> SeedInvoiceAsync(IServiceProvider services, long cookId)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();

        var invoice = new Invoice
        {
            CookId = cookId,
            PeriodStart = new DateOnly(2026, 11, 1),
            PeriodEnd = new DateOnly(2026, 12, 1),
            Amount = 99_000,
            DueAt = new DateTimeOffset(2026, 12, 8, 0, 0, 0, TimeSpan.Zero),
        };
        db.Add(invoice);
        await db.SaveChangesAsync();

        return invoice.Id;
    }
}
