using Preppa.Domain.Analytics;
using Preppa.Domain.Cooks;
using Preppa.Domain.Delivery;
using Preppa.Domain.Finance;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;
using Preppa.Domain.Platform;
using Preppa.Domain.Users;

namespace Preppa.Infrastructure.Tests.Tenancy;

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

    public required long AddressId { get; init; }

    public required long CookCustomerId { get; init; }

    /// <summary>The customer's own (personal) address.</summary>
    public required long PersonalAddressId { get; init; }

    public required long DishId { get; init; }

    public required long MenuId { get; init; }

    public required long MenuItemId { get; init; }

    /// <summary>Step 17: a catalog set holding <see cref="DishId"/>, and its row on the menu.</summary>
    public required long SetId { get; init; }

    public required long SetMenuItemId { get; init; }

    public required long OrderId { get; init; }

    public required Guid OrderClientRequestId { get; init; }

    public required long DeliveryTermsId { get; init; }

    public required long CourierLinkId { get; init; }

    public required long PaymentId { get; init; }

    public required long InvoiceId { get; init; }

    /// <summary>Every row this cook can see: its users, the cook itself and its cook-owned rows.</summary>
    public required IReadOnlyList<EntityRef> Rows { get; init; }

    public static long NextTelegramId() => Interlocked.Increment(ref _nextTelegramId);

    public static string NewToken() => Guid.NewGuid().ToString("N");

    public static User NewUser(string firstName) => new() { TelegramUserId = NextTelegramId(), FirstName = firstName };

    /// <summary>A valid order: one 30 000 so'm dish plus 5 000 so'm delivery.</summary>
    public static Order NewOrder(long cookId, long menuId, long cookCustomerId, long addressId, long createdBy) => new()
    {
        CookId = cookId,
        MenuId = menuId,
        CookCustomerId = cookCustomerId,
        AddressId = addressId,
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
        var address = new Address { CookId = cook.Id, Name = "IT Park", Lat = 41.3111, Lng = 69.2797 };
        db.CookBots.Add(bot);
        db.Addresses.Add(address);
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
        var profile = new CookCustomer { CookId = cook.Id, UserId = customer.Id, DefaultAddressId = address.Id };
        var template = new MessageTemplate { Key = "welcome", Lang = Language.Uz, Text = "Xush kelibsiz", CookId = cook.Id };
        var botError = new BotError { CookId = cook.Id, BotId = bot.BotId, Method = "sendMessage", ErrorCode = 403 };
        var analyticsEvent = new AnalyticsEvent { CookId = cook.Id, UserId = owner.Id, Type = EventType.CookRegistered };
        var creationRequest = new BotCreationRequest
        {
            CookId = cook.Id,
            CreatorTelegramId = owner.TelegramUserId!.Value,
            SuggestedUsername = "test_abc123_bot",
            ExpiresAt = DateTimeOffset.UtcNow.AddHours(1),
        };
        var groupLinkToken = new GroupLinkToken { CookId = cook.Id, Token = NewToken() };
        var setupStep = new CookBotSetupStep { CookId = cook.Id, CookBotId = bot.Id, Kind = BotSetupStepKind.Webhook };
        db.AddRange(group, profile, template, botError, analyticsEvent, creationRequest, groupLinkToken, setupStep);
        var audit = new AuditLogEntry
        {
            ActorType = AuditActorType.Owner,
            ActorUserId = adminUser.Id,
            CookId = cook.Id,
            ImpersonatingCookId = cook.Id,
            Action = "impersonation_started",
            Reason = "Test",
        };
        db.AuditLog.Add(audit);
        await db.SaveChangesAsync(cancellationToken);
        var groupAddress = new GroupAddress { CookId = cook.Id, GroupId = group.Id, AddressId = address.Id };
        db.GroupAddresses.Add(groupAddress);
        var personal = new Address
        {
            CookId = cook.Id, Kind = AddressKind.Personal, CookCustomerId = profile.Id, Name = "Uy",
            Lat = 41.2995, Lng = 69.2401, AddressText = "Chilonzor 9", Apartment = "12",
        };
        db.Addresses.Add(personal);
        await db.SaveChangesAsync(cancellationToken);

        var dish = new Dish { CookId = cook.Id, Name = "Osh", Category = DishCategory.SecondCourse, Price = 30_000 };
        var set = new DishSet { CookId = cook.Id, Name = "Tushlik set", Price = 55_000 };
        var menu = new DailyMenu
        {
            CookId = cook.Id,
            Date = new DateOnly(2026, 12, 3),
            DeadlineAt = new DateTimeOffset(2026, 12, 3, 5, 30, 0, TimeSpan.Zero),
            Status = MenuStatus.Open,
            SellMode = MenuSellMode.Mixed,
        };
        db.AddRange(dish, set, menu);
        await db.SaveChangesAsync(cancellationToken);

        var setItem = new DishSetItem { CookId = cook.Id, SetId = set.Id, DishId = dish.Id, Qty = 2 };
        var setMenuItem = new DailyMenuItem { CookId = cook.Id, MenuId = menu.Id, SetId = set.Id, Price = 55_000 };
        db.AddRange(setItem, setMenuItem);
        await db.SaveChangesAsync(cancellationToken);
        var menuSetItem = new DailyMenuSetItem { CookId = cook.Id, MenuItemId = setMenuItem.Id, DishId = dish.Id, Qty = 2 };
        db.Add(menuSetItem);

        var menuItem = new DailyMenuItem
        {
            CookId = cook.Id,
            MenuId = menu.Id,
            DishId = dish.Id,
            Price = 30_000,
            PortionLimit = 20,
            SoldCount = 1,
        };
        var post = new MenuPost
        {
            CookId = cook.Id,
            MenuId = menu.Id,
            GroupId = group.Id,
            Status = MenuPostStatus.Posted,
            MessageId = 42,
            PostedAt = DateTimeOffset.UtcNow,
        };
        var order = NewOrder(cook.Id, menu.Id, profile.Id, address.Id, customer.Id);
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
        var terms = new DeliveryTerms { CookId = cook.Id, Mode = DeliveryMode.Fixed, FixedFee = 5_000 };
        var courierLink = new CourierLink
        {
            CookId = cook.Id,
            MenuId = menu.Id,
            CourierName = "Jasur",
            AddressIds = [address.Id],
            Token = NewToken(),
            ExpiresAt = new DateTimeOffset(2026, 12, 4, 5, 0, 0, TimeSpan.Zero),
        };
        var invoice = new Invoice
        {
            CookId = cook.Id,
            PeriodStart = new DateOnly(2026, 11, 1),
            PeriodEnd = new DateOnly(2026, 12, 1),
            Amount = 99_000,
            DueAt = new DateTimeOffset(2026, 12, 8, 0, 0, 0, TimeSpan.Zero),
        };
        db.AddRange(orderItem, terms, courierLink, invoice);
        await db.SaveChangesAsync(cancellationToken);

        // Cook bonuses (2026-12-16): a catalog bonus on the dish row and its copy on the order line.
        var bonus = new BonusItem { CookId = cook.Id, Name = "Non" };
        db.Add(bonus);
        await db.SaveChangesAsync(cancellationToken);
        var menuItemBonus = new MenuItemBonus { CookId = cook.Id, MenuItemId = menuItem.Id, BonusItemId = bonus.Id, Position = 0 };
        var orderItemBonus = new OrderItemBonus { CookId = cook.Id, OrderItemId = orderItem.Id, BonusItemId = bonus.Id, Name = "Non", Position = 0 };
        db.AddRange(menuItemBonus, orderItemBonus);
        await db.SaveChangesAsync(cancellationToken);

        var payment = new Payment
        {
            CookId = cook.Id,
            CookCustomerId = profile.Id,
            Amount = 35_000,
            Method = PaymentMethod.Cash,
            Status = PaymentStatus.Pending,
            CourierLinkId = courierLink.Id,
            OrderId = order.Id,
        };
        var charge = new LedgerEntry
        {
            CookId = cook.Id,
            CookCustomerId = profile.Id,
            Type = LedgerEntryType.OrderCharge,
            Amount = -order.Total,
            OrderId = order.Id,
        };
        db.AddRange(payment, charge);
        await db.SaveChangesAsync(cancellationToken);

        var paymentEntry = new LedgerEntry
        {
            CookId = cook.Id,
            CookCustomerId = profile.Id,
            Type = LedgerEntryType.Payment,
            Amount = payment.Amount,
            PaymentId = payment.Id,
            CreatedBy = owner.Id,
        };
        var receipt = new PaymentReceipt
        {
            CookId = cook.Id,
            CookCustomerId = profile.Id,
            OrderId = order.Id,
            Status = ReceiptStatus.Pending,
            AmountAtUpload = order.Total,
            CardLast4 = "0007",
            ObjectKey = $"{cook.Id}/{Guid.CreateVersion7():N}",
            KeyId = "1",
            SizeBytes = 1_000,
            ClientRequestId = Guid.NewGuid(),
            UploadedBy = customer.Id,
        };
        // Step 19c: a finished WLCM order of the invoice (a finished one leaves room for a live one in tests).
        var invoiceOrder = new InvoicePaymentOrder
        {
            CookId = cook.Id,
            InvoiceId = invoice.Id,
            ExternalId = $"graph-inv-{invoice.Id}",
            Amount = invoice.Amount,
            Status = InvoicePaymentOrderStatus.Cancelled,
            UpdatedAt = new DateTimeOffset(2026, 12, 2, 5, 0, 0, TimeSpan.Zero),
        };
        // 21-qadam: the cook's public site and a name it had before.
        var site = new CookSite { CookId = cook.Id, Slug = $"cook-{cook.Id}", UpdatedAt = DateTimeOffset.UtcNow };
        var oldSlug = new CookSiteOldSlug { CookId = cook.Id, Slug = $"old-cook-{cook.Id}" };
        var webCart = new WebCart
        {
            CookId = cook.Id, MenuId = menu.Id, Token = WebCart.NewToken(), Lines = WebCart.Write([new WebCartLine(menuItem.Id, 1)]),
            ClientRequestId = Guid.NewGuid(), ExpiresAt = DateTimeOffset.UtcNow.AddHours(1),
        };
        var siteDay = new CookSiteDay { CookId = cook.Id, Date = new DateOnly(2026, 12, 29), Visits = 1 };
        db.AddRange(paymentEntry, receipt, invoiceOrder, site, oldSlug, webCart, siteDay);
        await db.SaveChangesAsync(cancellationToken);

        return new CookGraph
        {
            CookId = cook.Id,
            OwnerUserId = owner.Id,
            CustomerUserId = customer.Id,
            CookBotId = bot.Id,
            GroupId = group.Id,
            AddressId = address.Id,
            CookCustomerId = profile.Id,
            PersonalAddressId = personal.Id,
            DishId = dish.Id,
            MenuId = menu.Id,
            MenuItemId = menuItem.Id,
            SetId = set.Id,
            SetMenuItemId = setMenuItem.Id,
            OrderId = order.Id,
            OrderClientRequestId = order.ClientRequestId,
            DeliveryTermsId = terms.Id,
            CourierLinkId = courierLink.Id,
            PaymentId = payment.Id,
            InvoiceId = invoice.Id,
            Rows =
            [
                new(typeof(User), owner.Id),
                new(typeof(User), customer.Id),
                new(typeof(Cook), cook.Id),
                new(typeof(CookBot), bot.Id),
                new(typeof(Address), address.Id),
                new(typeof(TgGroup), group.Id),
                new(typeof(GroupAddress), groupAddress.Id),
                new(typeof(Address), personal.Id),
                new(typeof(BotCreationRequest), creationRequest.Id),
                new(typeof(GroupLinkToken), groupLinkToken.Id),
                new(typeof(CookBotSetupStep), setupStep.Id),
                new(typeof(CookCustomer), profile.Id),
                new(typeof(MessageTemplate), template.Id),
                new(typeof(BotError), botError.Id),
                new(typeof(AnalyticsEvent), analyticsEvent.Id),
                new(typeof(AuditLogEntry), audit.Id),
                new(typeof(Dish), dish.Id),
                new(typeof(DailyMenu), menu.Id),
                new(typeof(DailyMenuItem), menuItem.Id),
                new(typeof(DishSet), set.Id),
                new(typeof(DishSetItem), setItem.Id),
                new(typeof(DailyMenuItem), setMenuItem.Id),
                new(typeof(DailyMenuSetItem), menuSetItem.Id),
                new(typeof(MenuPost), post.Id),
                new(typeof(Order), order.Id),
                new(typeof(OrderItem), orderItem.Id),
                new(typeof(BonusItem), bonus.Id),
                new(typeof(MenuItemBonus), menuItemBonus.Id),
                new(typeof(OrderItemBonus), orderItemBonus.Id),
                new(typeof(DeliveryTerms), terms.Id),
                new(typeof(CourierLink), courierLink.Id),
                new(typeof(Payment), payment.Id),
                new(typeof(LedgerEntry), charge.Id),
                new(typeof(LedgerEntry), paymentEntry.Id),
                new(typeof(Invoice), invoice.Id),
                new(typeof(PaymentReceipt), receipt.Id),
                new(typeof(InvoicePaymentOrder), invoiceOrder.Id),
                new(typeof(CookSite), site.Id),
                new(typeof(CookSiteOldSlug), oldSlug.Id),
                new(typeof(WebCart), webCart.Id),
                new(typeof(CookSiteDay), siteDay.Id),
            ],
        };
    }
}
