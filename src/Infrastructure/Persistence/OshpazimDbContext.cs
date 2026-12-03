using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Analytics;
using Oshpazim.Domain.Cooks;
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

    /// <summary>The cook this context is scoped to; null means no tenant.</summary>
    internal long? CurrentCookId => tenant.CookId;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(OshpazimDbContext).Assembly);
        ModelConventions.Apply(modelBuilder);
    }
}
