using Oshpazim.Domain;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Platform;
using Oshpazim.Domain.Users;

namespace Oshpazim.Infrastructure.Tests.Tenancy;

/// <summary>Model-level guarantees: a new table cannot silently skip tenant isolation.</summary>
public sealed class TenantFilterCoverageTests
{
    /// <summary>
    /// Platform tables: no cook data, reached only by admin endpoints (roles, step 3) and platform processes
    /// (phone verification and location requests: the customer's own Mini App session and the bot webhook; received update ids: the
    /// bot webhook).
    /// </summary>
    private static readonly Type[] PlatformTables =
    [
        typeof(AdminUser), typeof(PhoneVerificationRequest), typeof(LocationRequest), typeof(Plan), typeof(Setting), typeof(Invite), typeof(Broadcast),
        typeof(ReceivedUpdate), typeof(OutboxMessage), typeof(RegistrationDraft), typeof(AlertThrottle),
        typeof(ImpersonationSession), typeof(WebhookCheck), typeof(ReceiptDeletion),
    ];

    /// <summary>
    /// Platform tables that still carry a <c>cook_id</c> (which cook was acted as or checked); they are not cook-owned,
    /// so neither the tenant filter nor the cook_id concurrency token applies.
    /// </summary>
    private static bool IsPlatformTable(Type type) => PlatformTables.Contains(type);

    [Fact]
    public void EveryEntityWithCookId_AndCookAndUser_HaveTenantFilter()
    {
        var unfiltered = TenantModel.Model.GetEntityTypes()
            .Where(entityType => entityType.FindProperty("CookId") is not null
                || entityType.ClrType == typeof(Cook)
                || entityType.ClrType == typeof(User))
            .Where(entityType => !TenantModel.HasTenantFilter(entityType) && !IsPlatformTable(entityType.ClrType))
            .Select(entityType => entityType.ClrType.Name)
            .ToArray();

        Assert.Empty(unfiltered);
    }

    [Fact]
    public void OnlyPlatformTables_AreUnfiltered()
    {
        var unfiltered = TenantModel.Model.GetEntityTypes()
            .Where(entityType => !TenantModel.HasTenantFilter(entityType))
            .Select(entityType => entityType.ClrType.Name)
            .Order();

        Assert.Equal(PlatformTables.Select(type => type.Name).Order(), unfiltered);
    }

    /// <summary>
    /// A navigation from an unfiltered (platform) entity to a tenant-filtered one resolves to nothing in a
    /// cook-scoped context (EF warning 10622). Platform tables reference users and cooks by id and join instead.
    /// </summary>
    [Fact]
    public void UnfilteredEntities_HaveNoNavigationToFilteredEntities()
    {
        var navigations = TenantModel.Model.GetEntityTypes()
            .Where(entityType => !TenantModel.HasTenantFilter(entityType))
            .SelectMany(entityType => entityType.GetNavigations())
            .Where(navigation => TenantModel.HasTenantFilter(navigation.TargetEntityType))
            .Select(navigation => $"{navigation.DeclaringEntityType.ClrType.Name}.{navigation.Name}")
            .ToArray();

        Assert.Empty(navigations);
    }

    [Fact]
    public void EveryReferenceBetweenCookOwnedTables_IncludesCookId()
    {
        var withoutCookId = TenantModel.Model.GetEntityTypes()
            .SelectMany(entityType => entityType.GetForeignKeys())
            .Where(foreignKey => typeof(ICookOwned).IsAssignableFrom(foreignKey.DeclaringEntityType.ClrType)
                && typeof(ICookOwned).IsAssignableFrom(foreignKey.PrincipalEntityType.ClrType))
            .Where(foreignKey => foreignKey.Properties.All(property => property.Name != nameof(ICookOwned.CookId))
                || foreignKey.PrincipalKey.Properties.All(property => property.Name != nameof(ICookOwned.CookId)))
            .Select(foreignKey => $"{foreignKey.DeclaringEntityType.ClrType.Name} -> {foreignKey.PrincipalEntityType.ClrType.Name}")
            .ToArray();

        Assert.Empty(withoutCookId);
    }

    [Fact]
    public void CookId_IsConcurrencyToken_OnEveryEntityWithCookId()
    {
        // Includes MessageTemplate and BotError, whose cook_id is nullable.
        var notToken = TenantModel.Model.GetEntityTypes()
            .Where(entityType => entityType.FindProperty(nameof(ICookOwned.CookId)) is not null
                && entityType.FindPrimaryKey() is not null)
            .Where(entityType => !IsPlatformTable(entityType.ClrType))
            .Where(entityType => !entityType.FindProperty(nameof(ICookOwned.CookId))!.IsConcurrencyToken)
            .Select(entityType => entityType.ClrType.Name)
            .ToArray();

        Assert.Empty(notToken);
    }
}
