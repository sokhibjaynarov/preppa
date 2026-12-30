using Microsoft.EntityFrameworkCore;
using Preppa.Domain.Analytics;
using Preppa.Domain.Cooks;
using Preppa.Domain.Delivery;
using Preppa.Domain.Finance;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;
using Preppa.Domain.Platform;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence.Conventions;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Infrastructure.Persistence;

public sealed partial class PreppaDbContext(DbContextOptions<PreppaDbContext> options, ICookTenant tenant)
    : DbContext(options)
{
    public DbSet<User> Users => Set<User>();

    public DbSet<AdminUser> AdminUsers => Set<AdminUser>();

    public DbSet<PhoneVerificationRequest> PhoneVerificationRequests => Set<PhoneVerificationRequest>();

    public DbSet<LocationRequest> LocationRequests => Set<LocationRequest>();

    public DbSet<Plan> Plans => Set<Plan>();

    public DbSet<Setting> Settings => Set<Setting>();

    public DbSet<Invite> Invites => Set<Invite>();

    public DbSet<Broadcast> Broadcasts => Set<Broadcast>();

    public DbSet<AuditLogEntry> AuditLog => Set<AuditLogEntry>();

    public DbSet<MessageTemplate> MessageTemplates => Set<MessageTemplate>();

    public DbSet<BotError> BotErrors => Set<BotError>();

    public DbSet<ImpersonationSession> ImpersonationSessions => Set<ImpersonationSession>();

    public DbSet<WebhookCheck> WebhookChecks => Set<WebhookCheck>();

    public DbSet<ReceivedUpdate> ReceivedUpdates => Set<ReceivedUpdate>();

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    public DbSet<AlertThrottle> AlertThrottles => Set<AlertThrottle>();

    public DbSet<RegistrationDraft> RegistrationDrafts => Set<RegistrationDraft>();

    public DbSet<BotCreationRequest> BotCreationRequests => Set<BotCreationRequest>();

    public DbSet<GroupLinkToken> GroupLinkTokens => Set<GroupLinkToken>();

    public DbSet<Cook> Cooks => Set<Cook>();

    public DbSet<CookBot> CookBots => Set<CookBot>();

    public DbSet<CookBotSetupStep> CookBotSetupSteps => Set<CookBotSetupStep>();

    public DbSet<CookSite> CookSites => Set<CookSite>();

    public DbSet<CookSiteOldSlug> CookSiteOldSlugs => Set<CookSiteOldSlug>();

    public DbSet<CookSiteDay> CookSiteDays => Set<CookSiteDay>();

    public DbSet<WebCart> WebCarts => Set<WebCart>();

    public DbSet<TgGroup> TgGroups => Set<TgGroup>();

    public DbSet<GroupAddress> GroupAddresses => Set<GroupAddress>();

    public DbSet<Address> Addresses => Set<Address>();

    public DbSet<CookCustomer> CookCustomers => Set<CookCustomer>();

    public DbSet<AnalyticsEvent> Events => Set<AnalyticsEvent>();

    public DbSet<Dish> Dishes => Set<Dish>();

    public DbSet<DailyMenu> DailyMenus => Set<DailyMenu>();

    public DbSet<DailyMenuItem> DailyMenuItems => Set<DailyMenuItem>();

    public DbSet<DishSet> DishSets => Set<DishSet>();

    public DbSet<DishSetItem> DishSetItems => Set<DishSetItem>();

    public DbSet<DailyMenuSetItem> DailyMenuSetItems => Set<DailyMenuSetItem>();

    public DbSet<BonusItem> BonusItems => Set<BonusItem>();

    public DbSet<MenuItemBonus> MenuItemBonuses => Set<MenuItemBonus>();

    public DbSet<MenuPost> MenuPosts => Set<MenuPost>();

    public DbSet<Order> Orders => Set<Order>();

    public DbSet<OrderItem> OrderItems => Set<OrderItem>();

    public DbSet<OrderItemBonus> OrderItemBonuses => Set<OrderItemBonus>();

    public DbSet<DeliveryTerms> DeliveryTerms => Set<DeliveryTerms>();

    public DbSet<CourierLink> CourierLinks => Set<CourierLink>();

    public DbSet<Payment> Payments => Set<Payment>();

    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();

    public DbSet<Invoice> Invoices => Set<Invoice>();

    public DbSet<InvoicePaymentOrder> InvoicePaymentOrders => Set<InvoicePaymentOrder>();

    public DbSet<PaymentReceipt> PaymentReceipts => Set<PaymentReceipt>();

    public DbSet<ReceiptDeletion> ReceiptDeletions => Set<ReceiptDeletion>();

    /// <summary>The v_cook_daily_stats materialized view; refresh it with <see cref="Views.CookDailyStatsView.RefreshAsync"/>.</summary>
    public DbSet<CookDailyStat> CookDailyStats => Set<CookDailyStat>();

    /// <summary>The cook this context is scoped to; null means no tenant.</summary>
    internal long? CurrentCookId => tenant.CookId;

    /// <summary>The customer acting in their own Mini App session; null when the cook acts.</summary>
    internal long? CurrentCustomerUserId => tenant.CustomerUserId;

    /// <summary>Nobody in particular, on the cook's public site (<see cref="CookTenant.SetVisitor"/>).</summary>
    internal bool IsVisitor => tenant.CustomerUserId == CookTenant.VisitorUserId;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(PreppaDbContext).Assembly);
        ModelConventions.Apply(modelBuilder);
        ApplyTenantFilters(modelBuilder);
    }
}
