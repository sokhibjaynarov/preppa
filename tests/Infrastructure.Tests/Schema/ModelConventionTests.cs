using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Preppa.Infrastructure.Tests.Schema;

public sealed partial class ModelConventionTests(PostgresFixture fixture)
{
    [Fact]
    public void EveryEnumProperty_HasCheckConstraintWithExactlyItsValues()
    {
        var violations = new List<string>();

        foreach (var entityType in DesignTimeModel().GetEntityTypes())
        {
            var table = entityType.GetTableName();
            if (table is null)
            {
                continue;
            }

            var storeObject = StoreObjectIdentifier.Table(table, entityType.GetSchema());
            foreach (var property in entityType.GetProperties())
            {
                var enumType = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
                if (!enumType.IsEnum)
                {
                    continue;
                }

                var column = property.GetColumnName(storeObject);
                var values = Enum.GetNames(enumType).Select(ToSnakeCase).ToArray();
                var expectedSql = $"{column} IN ({string.Join(", ", values.Select(v => $"'{v}'"))})";
                var constraint = entityType.GetCheckConstraints().SingleOrDefault(c => c.Name == $"ck_{table}_{column}");

                if (constraint?.Sql != expectedSql)
                {
                    violations.Add($"{table}.{column}: expected CHECK ({expectedSql}), found {constraint?.Sql ?? "none"}");
                }

                var converter = property.GetValueConverter();
                foreach (var (member, expected) in Enum.GetValues(enumType).Cast<object>().Zip(values))
                {
                    var stored = converter?.ConvertToProvider(member);
                    if (!Equals(stored, expected))
                    {
                        violations.Add($"{table}.{column}: {member} is stored as '{stored}', expected '{expected}'");
                    }
                }
            }
        }

        Assert.Empty(violations);
    }

    [Fact]
    public void EveryForeignKey_IsRestrict()
    {
        var notRestrict = DesignTimeModel().GetEntityTypes()
            .SelectMany(entityType => entityType.GetForeignKeys())
            .Where(foreignKey => foreignKey.DeleteBehavior != DeleteBehavior.Restrict)
            .Select(foreignKey => $"{foreignKey.DeclaringEntityType.ShortName()} -> "
                + $"{foreignKey.PrincipalEntityType.ShortName()}: {foreignKey.DeleteBehavior}")
            .ToArray();

        // Removing an admin (step 14, Task 12) ends their impersonation sessions and keeps their broadcasts without an author.
        // Bonus links go with their menu row or order line: the release before bonuses deletes those rows without knowing
        // the links, and a rollback runs it on this schema.
        Assert.Equal(
            [
                "Broadcast -> AdminUser: SetNull",
                "ImpersonationSession -> AdminUser: Cascade",
                "MenuItemBonus -> DailyMenuItem: Cascade",
                "OrderItemBonus -> OrderItem: Cascade",
            ],
            notRestrict.Order(StringComparer.Ordinal));
    }

    // Check constraints are kept only in the design-time model, not the read-optimized runtime one.
    private IModel DesignTimeModel()
    {
        using var db = fixture.CreateContext(cookId: null);
        return db.GetService<IDesignTimeModel>().Model;
    }

    // Independent of the production converter on purpose: the test is a second implementation.
    private static string ToSnakeCase(string name) => UpperCaseBoundary().Replace(name, "_$1").ToLowerInvariant();

    [GeneratedRegex("(?<!^)([A-Z])")]
    private static partial Regex UpperCaseBoundary();
}
