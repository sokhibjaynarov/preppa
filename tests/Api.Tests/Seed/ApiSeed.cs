using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Orders;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using Oshpazim.Infrastructure.Telegram;

namespace Oshpazim.Api.Tests.Seed;

/// <param name="WebhookSecret">The bot's expected <c>X-Telegram-Bot-Api-Secret-Token</c>.</param>
public sealed record SeededCook(long CookId, long OwnerUserId, long OwnerTelegramId, long BotId, string BotToken, string WebhookSecret);

public sealed record SeededAdmin(long UserId, long TelegramId);

public sealed record SeededCookData(long MenuId, long OrderId, long CookCustomerId);

public sealed record SeededPhoneCustomer(long UserId, long CookCustomerId, string Phone, long? OrderId);

/// <summary>
/// Rows for API tests, inserted through a context with no tenant. Telegram ids, bot ids and tokens are unique
/// per call, so tests can seed into the shared database in parallel.
/// </summary>
public static class ApiSeed
{
    private static long _nextTelegramId = 7_000_000;
    private static long _nextBotId = 8_000_000;
    private static long _nextPhone = 1_000_000;

    public static long NextTelegramId() => Interlocked.Increment(ref _nextTelegramId);

    /// <summary>A unique Uzbek mobile number in E.164 (<c>+99890</c> and seven digits).</summary>
    public static string NextPhone() =>
        "+99890" + Interlocked.Increment(ref _nextPhone).ToString(CultureInfo.InvariantCulture);

    /// <summary>A Telegram-shaped token (<c>&lt;bot id&gt;:&lt;secret&gt;</c>) unique to one bot.</summary>
    public static string NewBotToken(long botId) => $"{botId}:{Guid.NewGuid():N}";

    public static async Task<SeededCook> SeedCookAsync(
        IServiceProvider services,
        string? botToken = null,
        CookBotStatus status = CookBotStatus.Active,
        bool cookChatAccess = false)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        var protector = scope.ServiceProvider.GetRequiredService<IBotTokenProtector>();

        var botId = Interlocked.Increment(ref _nextBotId);
        var token = botToken ?? NewBotToken(botId);
        var telegramId = NextTelegramId();
        var webhookSecret = Guid.NewGuid().ToString("N");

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
            WebhookSecret = webhookSecret,
            Status = status,

            // Whether the cook pressed Start in their own bot (cook messages come from it then).
            CookChatAccess = cookChatAccess,

            // An existing, set-up bot: the provisioning worker leaves it alone.
            ProfileSyncedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();

        return new SeededCook(cook.Id, owner.Id, telegramId, botId, token, webhookSecret);
    }

    /// <summary>A user with an <c>admin_users</c> row of the given role.</summary>
    public static async Task<SeededAdmin> SeedAdminAsync(IServiceProvider services, AdminRole role)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();

        var telegramId = NextTelegramId();
        var user = new User { TelegramUserId = telegramId, FirstName = "Admin" };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        db.AdminUsers.Add(new AdminUser { UserId = user.Id, Role = role });
        await db.SaveChangesAsync();

        return new SeededAdmin(user.Id, telegramId);
    }

    /// <summary>One menu, one address, one customer profile and one order of the cook.</summary>
    public static async Task<SeededCookData> SeedCookDataAsync(IServiceProvider services, long cookId)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();

        var customer = new User { TelegramUserId = NextTelegramId(), FirstName = "Customer" };
        var address = new Address { CookId = cookId, Name = "Address " + Guid.NewGuid().ToString("N"), Lat = 41.3111, Lng = 69.2797, DeliveryFee = 5_000 };
        var menu = new DailyMenu
        {
            CookId = cookId,
            Date = new DateOnly(2026, 12, 3),
            DeadlineAt = new DateTimeOffset(2026, 12, 3, 5, 30, 0, TimeSpan.Zero),
            Status = MenuStatus.Open,
        };
        db.AddRange(customer, address, menu);
        await db.SaveChangesAsync();

        var profile = new CookCustomer { CookId = cookId, UserId = customer.Id, DefaultAddressId = address.Id };
        db.Add(profile);
        await db.SaveChangesAsync();

        var order = new Order
        {
            CookId = cookId,
            MenuId = menu.Id,
            CookCustomerId = profile.Id,
            AddressId = address.Id,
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

    /// <summary>
    /// A phone customer the cook added by name and phone: a user with no Telegram id and a profile at the cook.
    /// With <paramref name="withOrder"/>, the profile also has one order, placed by the cook (a phone order).
    /// </summary>
    public static async Task<SeededPhoneCustomer> SeedPhoneCustomerAsync(
        IServiceProvider services,
        long cookId,
        string? phone = null,
        bool withOrder = false)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();

        var number = phone ?? NextPhone();
        var user = new User { TelegramUserId = null, FirstName = "Bahrom aka", Phone = number };
        var profile = new CookCustomer { CookId = cookId, User = user };
        db.Add(profile);
        await db.SaveChangesAsync();

        if (!withOrder)
        {
            return new SeededPhoneCustomer(user.Id, profile.Id, number, null);
        }

        var ownerUserId = await db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
            .Where(cook => cook.Id == cookId)
            .Select(cook => cook.OwnerUserId)
            .SingleAsync();
        var address = new Address { CookId = cookId, Name = "Address " + Guid.NewGuid().ToString("N"), Lat = 41.3111, Lng = 69.2797, DeliveryFee = 5_000 };
        var menu = new DailyMenu
        {
            CookId = cookId,
            Date = new DateOnly(2026, 12, 3),
            DeadlineAt = new DateTimeOffset(2026, 12, 3, 5, 30, 0, TimeSpan.Zero),
            Status = MenuStatus.Open,
        };
        db.AddRange(address, menu);
        await db.SaveChangesAsync();

        var order = new Order
        {
            CookId = cookId,
            MenuId = menu.Id,
            CookCustomerId = profile.Id,
            AddressId = address.Id,
            Subtotal = 30_000,
            DeliveryFee = 5_000,
            Discount = 0,
            Total = 35_000,
            PaymentMethod = OrderPaymentMethod.Cash,
            CreatedBy = ownerUserId,
            ClientRequestId = Guid.NewGuid(),
        };
        db.Add(order);
        await db.SaveChangesAsync();

        return new SeededPhoneCustomer(user.Id, profile.Id, number, order.Id);
    }

    /// <summary>A customer profile of an existing user at the cook, as the user's own Mini App session creates it.</summary>
    public static async Task<long> SeedCustomerProfileAsync(IServiceProvider services, long cookId, long userId)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();

        var profile = new CookCustomer { CookId = cookId, UserId = userId };
        db.Add(profile);
        await db.SaveChangesAsync();

        return profile.Id;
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
