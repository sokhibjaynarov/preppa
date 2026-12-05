using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Oshpazim.Infrastructure.Persistence.Conventions;

/// <summary>Rules every table follows, applied once after the entity configurations.</summary>
internal static class ModelConventions
{
    public static void Apply(ModelBuilder modelBuilder)
    {
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            // Business data is never deleted by cascade, unless an entity configuration says so on purpose.
            foreach (var foreignKey in entityType.GetForeignKeys())
            {
                if (((IConventionForeignKey)foreignKey).GetDeleteBehaviorConfigurationSource() != ConfigurationSource.Explicit)
                {
                    foreignKey.DeleteBehavior = DeleteBehavior.Restrict;
                }
            }

            var table = entityType.GetTableName();
            if (table is null)
            {
                continue;
            }

            entityType.FindProperty("CreatedAt")?.SetDefaultValueSql("now()");

            var storeObject = StoreObjectIdentifier.Table(table, entityType.GetSchema());
            foreach (var property in entityType.GetProperties())
            {
                var enumType = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
                if (!enumType.IsEnum)
                {
                    continue;
                }

                var column = property.GetColumnName(storeObject)
                    ?? throw new InvalidOperationException($"{entityType.ShortName()}.{property.Name} has no column.");
                property.SetValueConverter(SnakeCaseEnum.CreateConverter(enumType));
                entityType.AddCheckConstraint($"ck_{table}_{column}", SnakeCaseEnum.CheckSql(column, enumType));
            }
        }
    }
}
