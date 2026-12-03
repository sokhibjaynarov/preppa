using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Oshpazim.Domain;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Platform;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Infrastructure.Persistence;

/// <summary>
/// Tenant isolation, all in one place:
/// reads — the <see cref="TenantFilter.Name"/> query filter (no tenant means no rows);
/// writes — <see cref="EnforceTenantOnWrites"/>, cook_id as a concurrency token, and
/// <see cref="EnsureChangedUsersAreVisibleAsync"/> for users (they have no cook_id);
/// references — composite (x_id, cook_id) foreign keys in the entity configurations.
/// </summary>
public sealed partial class OshpazimDbContext
{
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        EnforceTenantOnWrites();
        EnsureChangedUsersAreVisibleAsync(sync: true, CancellationToken.None).GetAwaiter().GetResult();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override async Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        EnforceTenantOnWrites();
        await EnsureChangedUsersAreVisibleAsync(sync: false, cancellationToken);
        return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void ApplyTenantFilters(ModelBuilder modelBuilder)
    {
        var applyCookOwned = typeof(OshpazimDbContext).GetMethod(
            nameof(ApplyCookOwnedFilter),
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;

        foreach (var entityType in modelBuilder.Model.GetEntityTypes().ToArray())
        {
            if (typeof(ICookOwned).IsAssignableFrom(entityType.ClrType))
            {
                applyCookOwned.MakeGenericMethod(entityType.ClrType).Invoke(this, [modelBuilder]);
            }
        }

        modelBuilder.Entity<Cook>().HasQueryFilter(
            TenantFilter.Name,
            cook => CurrentCookId != null && cook.Id == CurrentCookId);

        // Shared templates (cook_id NULL) are readable by every cook; writing them is not (see the guard).
        modelBuilder.Entity<MessageTemplate>().HasQueryFilter(
            TenantFilter.Name,
            template => CurrentCookId != null && (template.CookId == null || template.CookId == CurrentCookId));

        // Platform bot errors (cook_id NULL) are never visible to a cook.
        modelBuilder.Entity<BotError>().HasQueryFilter(
            TenantFilter.Name,
            error => CurrentCookId != null && error.CookId == CurrentCookId);

        // As for cook-owned rows: a forged attach (another row's id, this cook's cook_id) updates nothing.
        // For a NULL original value EF emits "cook_id IS NULL", so platform edits of shared rows still work.
        modelBuilder.Entity<MessageTemplate>().Property(template => template.CookId).IsConcurrencyToken();
        modelBuilder.Entity<BotError>().Property(error => error.CookId).IsConcurrencyToken();

        // A user is visible to a cook only as that cook's customer or owner.
        modelBuilder.Entity<User>().HasQueryFilter(
            TenantFilter.Name,
            user => CurrentCookId != null
                && (user.CustomerProfiles.Any(profile => profile.CookId == CurrentCookId)
                    || user.OwnedCooks.Any(cook => cook.Id == CurrentCookId)));
    }

    private void ApplyCookOwnedFilter<TEntity>(ModelBuilder modelBuilder)
        where TEntity : class, ICookOwned
    {
        var entity = modelBuilder.Entity<TEntity>();
        entity.HasQueryFilter(TenantFilter.Name, row => CurrentCookId != null && row.CookId == CurrentCookId);

        // UPDATE and DELETE always carry "AND cook_id = @original": a row attached with a forged id
        // (another cook's id, this cook's cook_id) matches nothing instead of overwriting.
        if (entity.Metadata.FindPrimaryKey() is not null)
        {
            entity.Property(row => row.CookId).IsConcurrencyToken();
        }
    }

    private void EnforceTenantOnWrites()
    {
        if (CurrentCookId is not long cookId)
        {
            return;
        }

        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }

            switch (entry.Entity)
            {
                case ICookOwned:
                    var cookIdProperty = entry.Property(nameof(ICookOwned.CookId));

                    // Unset: 0, or a temporary value EF generates because cook_id is part of the (id, cook_id) key.
                    if (entry.State == EntityState.Added
                        && (cookIdProperty.IsTemporary || (long)cookIdProperty.CurrentValue! == 0))
                    {
                        cookIdProperty.CurrentValue = cookId;
                        cookIdProperty.IsTemporary = false;
                    }

                    RequireCook(entry, cookIdProperty.CurrentValue, cookId);
                    if (entry.State != EntityState.Added)
                    {
                        RequireCook(entry, cookIdProperty.OriginalValue, cookId);
                    }

                    break;

                case Cook cook:
                    if (entry.State == EntityState.Added)
                    {
                        throw new CrossTenantWriteException("A cook-scoped context cannot create cooks.");
                    }

                    RequireCook(entry, cook.Id, cookId);
                    break;

                case MessageTemplate or BotError:
                    RequireCook(entry, entry.Property("CookId").CurrentValue, cookId);
                    if (entry.State != EntityState.Added)
                    {
                        RequireCook(entry, entry.Property("CookId").OriginalValue, cookId);
                    }

                    break;
            }
        }
    }

    /// <summary>
    /// Users have no cook_id, so the row's owner cannot be checked locally. A cook-scoped context may
    /// update or delete only users its filter lets it see (its customers and its owner), or a user whose
    /// first customer profile at this cook is added in the same save.
    /// </summary>
    private async Task EnsureChangedUsersAreVisibleAsync(bool sync, CancellationToken cancellationToken)
    {
        if (CurrentCookId is not long cookId)
        {
            return;
        }

        var changedIds = ChangeTracker.Entries<User>()
            .Where(entry => entry.State is EntityState.Modified or EntityState.Deleted)
            .Select(entry => (long)entry.Property(user => user.Id).OriginalValue)
            .ToHashSet();
        if (changedIds.Count == 0)
        {
            return;
        }

        changedIds.ExceptWith(ChangeTracker.Entries<CookCustomer>()
            .Where(entry => entry.State == EntityState.Added && entry.Entity.CookId == cookId)
            .Select(entry => entry.Entity.UserId));

        var query = Users.AsNoTracking().Where(user => changedIds.Contains(user.Id)).Select(user => user.Id);
        var visible = sync ? query.ToList() : await query.ToListAsync(cancellationToken);
        changedIds.ExceptWith(visible);

        if (changedIds.Count > 0)
        {
            throw new CrossTenantWriteException(
                $"Cook {cookId} cannot change users {string.Join(", ", changedIds)}: they are not its customers or owner.");
        }
    }

    private static void RequireCook(EntityEntry entry, object? owner, long cookId)
    {
        if (owner is not long ownerId || ownerId != cookId)
        {
            throw new CrossTenantWriteException(
                $"Cook {cookId} cannot {entry.State.ToString().ToLowerInvariant()} "
                + $"{entry.Metadata.ClrType.Name} owned by {owner ?? "no cook"}.");
        }
    }
}
