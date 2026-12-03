using Oshpazim.Domain.Analytics;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Orders;
using Oshpazim.Domain.Platform;
using Oshpazim.Domain.Users;

namespace Oshpazim.Infrastructure.Tests.Tenancy;

public sealed record EntityRef(Type Entity, long Id);

/// <summary>
/// One cook with at least one row in every cook-owned table, inserted through a context with no tenant.
/// Telegram ids and tokens are unique per call, so tests can seed into the shared database in parallel.
/// </summary>
public sealed class CookGraph
{
    private static long _nextTelegramId = 1_000_000;

    public required long CookId { get; init; }

    public required long OwnerUserId { get; init; }

    public required long CustomerUserId { get; init; }

    public required long CookBotId { get; init; }

    public required long GroupId { get; init; }

    public required long OfficeId { get; init; }

    public required long CookCustomerId { get; init; }

    public required long DishId { get; init; }

    public required long MenuId { get; init; }

    public required long MenuItemId { get; init; }

    public required long OrderId { get; init; }

    public required Guid OrderClientRequestId { get; init; }

    /// <summary>Every row this cook can see: its users, the cook itself and its cook-owned rows.</summary>
    public required IReadOnlyList<EntityRef> Rows { get; init; }

    public static long NextTelegramId() => Interlocked.Increment(ref _nextTelegramId);

    public static string NewToken() => Guid.NewGuid().ToString("N");

    public static User NewUser(string firstName) => new() { TelegramUserId = NextTelegramId(), FirstName = firstName };

    /// <summary>A valid order: one 30 000 so'm dish plus 5 000 so'm delivery.</summary>
    public static Order NewOrder(long cookId, long menuId, long cookCustomerId, long officeId, long createdBy) => new()
    {
        CookId = cookId,
        MenuId = menuId,
        CookCustomerId = cookCustomerId,
        OfficeId = officeId,
        Subtotal = 30_000,
        DeliveryFee = 5_000,
        Discount = 0,
        Total = 35_000,
        PaymentMethod = OrderPaymentMethod.Cash,
        CreatedBy = createdBy,
        ClientRequestId = Guid.NewGuid(),
    };

    public static async Task<CookGraph> SeedAsync(PostgresFixture fixture, CancellationToken cancellationToken)
    {
        await using var db = fixture.CreateContext(cookId: null);

        var owner = NewUser("Malika");
        var customer = NewUser("Aziz");
        var adminUser = NewUser("Admin");
        db.Users.AddRange(owner, customer, adminUser);
        await db.SaveChangesAsync(cancellationToken);

        var admin = new AdminUser { UserId = adminUser.Id, Role = AdminRole.Owner };
        var cook = new Cook { OwnerUserId = owner.Id, DisplayName = "Malika opa" };
        db.AdminUsers.Add(admin);
        db.Cooks.Add(cook);
        await db.SaveChangesAsync(cancellationToken);

        var bot = new CookBot
        {
            CookId = cook.Id,
            BotId = NextTelegramId(),
            Username = $"cook_{cook.Id}_bot",
            TokenEncrypted = [1, 2, 3],
            WebhookSecret = NewToken(),
        };
        var office = new Office { CookId = cook.Id, Name = "IT Park", DeliveryFee = 5_000 };
        db.CookBots.Add(bot);
        db.Offices.Add(office);
        await db.SaveChangesAsync(cancellationToken);

        var group = new TgGroup
        {
            CookId = cook.Id,
            CookBotId = bot.Id,
            ChatId = -NextTelegramId(),
            Title = "IT Park tushlik",
            BotStatus = GroupBotStatus.Member,
            LinkedAt = DateTimeOffset.UtcNow,
        };
        var profile = new CookCustomer { CookId = cook.Id, UserId = customer.Id, OfficeId = office.Id };
        var template = new MessageTemplate { Key = "welcome", Lang = Language.Uz, Text = "Xush kelibsiz", CookId = cook.Id };
        var botError = new BotError { CookId = cook.Id, BotId = bot.BotId, Method = "sendMessage", ErrorCode = 403 };
        var analyticsEvent = new AnalyticsEvent { CookId = cook.Id, UserId = owner.Id, Type = EventType.CookRegistered };
        db.AddRange(group, profile, template, botError, analyticsEvent);
        db.AuditLog.Add(new AuditLogEntry
        {
            AdminUserId = admin.Id,
            ImpersonatingCookId = cook.Id,
            Action = "impersonation_started",
            Reason = "Test",
        });
        await db.SaveChangesAsync(cancellationToken);

        var dish = new Dish { CookId = cook.Id, Name = "Osh", Category = DishCategory.SecondCourse, Price = 30_000 };
        var menu = new DailyMenu
        {
            CookId = cook.Id,
            Date = new DateOnly(2026, 12, 3),
            DeadlineAt = new DateTimeOffset(2026, 12, 3, 5, 30, 0, TimeSpan.Zero),
            Status = MenuStatus.Open,
        };
        db.AddRange(dish, menu);
        await db.SaveChangesAsync(cancellationToken);

        var menuItem = new DailyMenuItem
        {
            CookId = cook.Id,
            MenuId = menu.Id,
            DishId = dish.Id,
            Price = 30_000,
            PortionLimit = 20,
            SoldCount = 1,
        };
        var post = new MenuPost { CookId = cook.Id, MenuId = menu.Id, GroupId = group.Id, MessageId = 42 };
        var order = NewOrder(cook.Id, menu.Id, profile.Id, office.Id, customer.Id);
        db.AddRange(menuItem, post, order);
        await db.SaveChangesAsync(cancellationToken);

        var orderItem = new OrderItem
        {
            CookId = cook.Id,
            OrderId = order.Id,
            MenuItemId = menuItem.Id,
            Qty = 1,
            UnitPrice = 30_000,
            LineTotal = 30_000,
        };
        db.Add(orderItem);
        await db.SaveChangesAsync(cancellationToken);

        return new CookGraph
        {
            CookId = cook.Id,
            OwnerUserId = owner.Id,
            CustomerUserId = customer.Id,
            CookBotId = bot.Id,
            GroupId = group.Id,
            OfficeId = office.Id,
            CookCustomerId = profile.Id,
            DishId = dish.Id,
            MenuId = menu.Id,
            MenuItemId = menuItem.Id,
            OrderId = order.Id,
            OrderClientRequestId = order.ClientRequestId,
            Rows =
            [
                new(typeof(User), owner.Id),
                new(typeof(User), customer.Id),
                new(typeof(Cook), cook.Id),
                new(typeof(CookBot), bot.Id),
                new(typeof(Office), office.Id),
                new(typeof(TgGroup), group.Id),
                new(typeof(CookCustomer), profile.Id),
                new(typeof(MessageTemplate), template.Id),
                new(typeof(BotError), botError.Id),
                new(typeof(AnalyticsEvent), analyticsEvent.Id),
                new(typeof(Dish), dish.Id),
                new(typeof(DailyMenu), menu.Id),
                new(typeof(DailyMenuItem), menuItem.Id),
                new(typeof(MenuPost), post.Id),
                new(typeof(Order), order.Id),
                new(typeof(OrderItem), orderItem.Id),
            ],
        };
    }
}
