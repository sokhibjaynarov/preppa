using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Preppa.Domain;
using Preppa.Domain.Cooks;
using Preppa.Domain.Finance;
using Preppa.Domain.Orders;
using Preppa.Domain.Platform;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Infrastructure.Persistence;

/// <summary>
/// Tenant isolation, all in one place:
/// reads — the <see cref="TenantFilter.Name"/> query filter (no tenant means no rows);
/// writes — <see cref="EnforceTenantOnWrites"/>, cook_id as a concurrency token, and
/// <see cref="EnsureChangedUsersAreVisibleAsync"/> for users (they have no cook_id);
/// references — composite (x_id, cook_id) foreign keys in the entity configurations.
/// </summary>
public sealed partial class PreppaDbContext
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
        var applyCookOwned = typeof(PreppaDbContext).GetMethod(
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

        // Audit rows about a cook (cook_id set) belong to that cook; platform-only rows (NULL) to no cook.
        // There is no cook-facing audit endpoint; the filter keeps a cook context from reading other cooks' rows.
        modelBuilder.Entity<AuditLogEntry>().HasQueryFilter(
            TenantFilter.Name,
            entry => CurrentCookId != null && entry.CookId == CurrentCookId);

        // As for cook-owned rows: a forged attach (another row's id, this cook's cook_id) updates nothing.
        // For a NULL original value EF emits "cook_id IS NULL", so platform edits of shared rows still work.
        modelBuilder.Entity<MessageTemplate>().Property(template => template.CookId).IsConcurrencyToken();
        modelBuilder.Entity<BotError>().Property(error => error.CookId).IsConcurrencyToken();
        modelBuilder.Entity<AuditLogEntry>().Property(entry => entry.CookId).IsConcurrencyToken();

        // A user is visible to a cook only as that cook's customer or owner.
        modelBuilder.Entity<User>().HasQueryFilter(
            TenantFilter.Name,
            user => CurrentCookId != null
                && (user.CustomerProfiles.Any(profile => profile.CookId == CurrentCookId)
                    || user.OwnedCooks.Any(cook => cook.Id == CurrentCookId)));

        ApplyCustomerFilters(modelBuilder);
    }

    /// <summary>
    /// In a customer's own session only their own rows of the customer-owned tables are visible (see
    /// <see cref="CustomerFilter"/>), so an endpoint that forgets to scope a query to the session still leaks nothing.
    /// Each filter names the customer's user explicitly instead of relying on another entity's filter.
    /// </summary>
    private void ApplyCustomerFilters(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CookCustomer>().HasQueryFilter(
            CustomerFilter.Name,
            profile => CurrentCustomerUserId == null || profile.UserId == CurrentCustomerUserId);

        // Shared addresses stay visible (which of them a customer may use is the endpoint's job: the signed group ref
        // or their default); a personal address only to the customer it belongs to. A visitor of the public site sees none.
        modelBuilder.Entity<Address>().HasQueryFilter(
            CustomerFilter.Name,
            address => CurrentCustomerUserId == null
                || (address.Kind == AddressKind.Shared && !IsVisitor)
                || CookCustomers.Any(profile => profile.Id == address.CookCustomerId && profile.UserId == CurrentCustomerUserId));

        modelBuilder.Entity<Order>().HasQueryFilter(
            CustomerFilter.Name,
            order => CurrentCustomerUserId == null
                || CookCustomers.Any(profile => profile.Id == order.CookCustomerId && profile.UserId == CurrentCustomerUserId));

        modelBuilder.Entity<OrderItem>().HasQueryFilter(
            CustomerFilter.Name,
            item => CurrentCustomerUserId == null
                || Orders.Any(order => order.Id == item.OrderId
                    && CookCustomers.Any(profile => profile.Id == order.CookCustomerId && profile.UserId == CurrentCustomerUserId)));

        // An order line's bonus copy: the session customer's own lines only, like the lines themselves.
        modelBuilder.Entity<OrderItemBonus>().HasQueryFilter(
            CustomerFilter.Name,
            copy => CurrentCustomerUserId == null
                || OrderItems.Any(item => item.Id == copy.OrderItemId
                    && Orders.Any(order => order.Id == item.OrderId
                        && CookCustomers.Any(profile => profile.Id == order.CookCustomerId && profile.UserId == CurrentCustomerUserId))));

        modelBuilder.Entity<LedgerEntry>().HasQueryFilter(
            CustomerFilter.Name,
            entry => CurrentCustomerUserId == null
                || CookCustomers.Any(profile => profile.Id == entry.CookCustomerId && profile.UserId == CurrentCustomerUserId));

        modelBuilder.Entity<Payment>().HasQueryFilter(
            CustomerFilter.Name,
            payment => CurrentCustomerUserId == null
                || CookCustomers.Any(profile => profile.Id == payment.CookCustomerId && profile.UserId == CurrentCustomerUserId));

        // Step 16: a customer sees only their own receipts (the image endpoint also checks the order).
        modelBuilder.Entity<PaymentReceipt>().HasQueryFilter(
            CustomerFilter.Name,
            receipt => CurrentCustomerUserId == null
                || CookCustomers.Any(profile => profile.Id == receipt.CookCustomerId && profile.UserId == CurrentCustomerUserId));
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

                    if (entry.Entity is CookCustomer)
                    {
                        RequireOwnCustomerProfile(entry, cookId);
                    }

                    break;

                case Cook cook:
                    if (entry.State == EntityState.Added)
                    {
                        throw new CrossTenantWriteException("A cook-scoped context cannot create cooks.");
                    }

                    RequireCook(entry, cook.Id, cookId);
                    break;

                case User when entry.State == EntityState.Added:
                    // Only the Telegram login (platform code) creates Telegram users; a cook adds phone customers.
                    if (entry.Property(nameof(User.TelegramUserId)).CurrentValue is not null)
                    {
                        throw new CrossTenantWriteException(
                            $"Cook {cookId} cannot create a user with a Telegram id; only phone customers.");
                    }

                    break;

                case MessageTemplate or BotError or AuditLogEntry:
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
    /// A profile links a cook to a person, so who it points at is fixed. In a tenant context a new profile
    /// is either the customer's own (their Mini App session) or a new phone customer created in the same save;
    /// it never points at an existing user picked by the cook. Its user_id never changes here: only the
    /// platform's profile-merge process (no tenant) may change it.
    /// </summary>
    private void RequireOwnCustomerProfile(EntityEntry entry, long cookId)
    {
        var userId = entry.Property(nameof(CookCustomer.UserId));
        if (entry.State == EntityState.Modified && !Equals(userId.CurrentValue, userId.OriginalValue))
        {
            throw new CrossTenantWriteException(
                $"Cook {cookId} cannot change the user of customer profile {entry.Property("Id").CurrentValue}.");
        }

        if (entry.State != EntityState.Added)
        {
            return;
        }

        var isNewUser = entry.Reference(nameof(CookCustomer.User)).TargetEntry?.State == EntityState.Added;
        var isOwnSession = CurrentCustomerUserId is long customerUserId && Equals(userId.CurrentValue, customerUserId);
        if (!isNewUser && !isOwnSession)
        {
            throw new CrossTenantWriteException(
                $"Cook {cookId} cannot create a profile for existing user {userId.CurrentValue}: "
                + "only the customer's own session or a new phone customer can.");
        }
    }

    /// <summary>
    /// Users have no cook_id, so the row's owner cannot be checked locally. A cook-scoped context may
    /// update or delete only users its filter lets it see (its customers and its owner), or, in a customer's
    /// own session, that customer while their first profile at this cook is added in the same save.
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

        if (CurrentCustomerUserId is long customerUserId
            && ChangeTracker.Entries<CookCustomer>().Any(entry => entry.State == EntityState.Added
                && entry.Entity.CookId == cookId
                && entry.Entity.UserId == customerUserId))
        {
            changedIds.Remove(customerUserId);
        }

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
