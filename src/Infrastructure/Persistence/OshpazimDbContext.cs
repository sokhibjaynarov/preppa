using Microsoft.EntityFrameworkCore;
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

    /// <summary>The cook this context is scoped to; null means no tenant.</summary>
    internal long? CurrentCookId => tenant.CookId;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(OshpazimDbContext).Assembly);
        ModelConventions.Apply(modelBuilder);
    }
}
