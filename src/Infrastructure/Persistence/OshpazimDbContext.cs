using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Analytics;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Orders;
using Oshpazim.Domain.Platform;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence.Conventions;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Infrastructure.Persistence;

public sealed class OshpazimDbContext(DbContextOptions<OshpazimDbContext> options, ICookTenant tenant)
    : DbContext(options)
{
    public DbSet<User> Users => Set<User>();

    public DbSet<AdminUser> AdminUsers => Set<AdminUser>();

    public DbSet<Plan> Plans => Set<Plan>();

    public DbSet<Setting> Settings => Set<Setting>();

    public DbSet<Invite> Invites => Set<Invite>();

    public DbSet<Broadcast> Broadcasts => Set<Broadcast>();

    public DbSet<AuditLogEntry> AuditLog => Set<AuditLogEntry>();

    public DbSet<MessageTemplate> MessageTemplates => Set<MessageTemplate>();

    public DbSet<BotError> BotErrors => Set<BotError>();

    public DbSet<Cook> Cooks => Set<Cook>();

    public DbSet<CookBot> CookBots => Set<CookBot>();

    public DbSet<TgGroup> TgGroups => Set<TgGroup>();

    public DbSet<Office> Offices => Set<Office>();

    public DbSet<CookCustomer> CookCustomers => Set<CookCustomer>();

    public DbSet<AnalyticsEvent> Events => Set<AnalyticsEvent>();

    public DbSet<Dish> Dishes => Set<Dish>();

    public DbSet<DailyMenu> DailyMenus => Set<DailyMenu>();

    public DbSet<DailyMenuItem> DailyMenuItems => Set<DailyMenuItem>();

    public DbSet<MenuPost> MenuPosts => Set<MenuPost>();

    public DbSet<Order> Orders => Set<Order>();

    public DbSet<OrderItem> OrderItems => Set<OrderItem>();

    /// <summary>The cook this context is scoped to; null means no tenant.</summary>
    internal long? CurrentCookId => tenant.CookId;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(OshpazimDbContext).Assembly);
        ModelConventions.Apply(modelBuilder);
    }
}
