using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Infrastructure.Tests.Tenancy;

/// <summary>The EF model as tests see it, plus helpers to query any entity type by <see cref="Type"/>.</summary>
internal static class TenantModel
{
    private static readonly MethodInfo AllRowsMethod =
        typeof(TenantModel).GetMethod(nameof(AllRowsCoreAsync), BindingFlags.NonPublic | BindingFlags.Static)!;

    // Building the model needs no database connection.
    private static readonly Lazy<IModel> LazyModel = new(() =>
    {
        using var db = new DesignTimeDbContextFactory().CreateDbContext([]);
        return db.Model;
    });

    public static IModel Model => LazyModel.Value;

    public static bool HasTenantFilter(IReadOnlyEntityType entityType) =>
        entityType.GetDeclaredQueryFilters().Any(filter => filter.Key == TenantFilter.Name);

    /// <summary>Every entity type the tenant filter scopes, by CLR name (theory data must serialize).</summary>
    public static TheoryData<string> FilteredEntityNames() =>
        new(Model.GetEntityTypes().Where(HasTenantFilter).Select(entityType => entityType.ClrType.Name).Order());

    public static Type ClrType(string name) =>
        Model.GetEntityTypes().Single(entityType => entityType.ClrType.Name == name).ClrType;

    /// <summary>Every row of <paramref name="entity"/> the context's filters let through.</summary>
    public static Task<List<object>> AllRowsAsync(OshpazimDbContext db, Type entity, CancellationToken cancellationToken) =>
        (Task<List<object>>)AllRowsMethod.MakeGenericMethod(entity).Invoke(null, [db, cancellationToken])!;

    public static object? Read(object row, string property) => row.GetType().GetProperty(property)?.GetValue(row);

    private static async Task<List<object>> AllRowsCoreAsync<T>(OshpazimDbContext db, CancellationToken cancellationToken)
        where T : class =>
        (await db.Set<T>().AsNoTracking().ToListAsync(cancellationToken)).Cast<object>().ToList();
}
