using Microsoft.EntityFrameworkCore;

namespace Preppa.Infrastructure.Tests.Schema;

public sealed class SchemaTests(PostgresFixture fixture)
{
    private static readonly string[] ForbiddenTypes =
    [
        "real", "money", "timestamp without time zone", "time with time zone",
    ];

    private readonly SchemaCatalog _catalog = new(fixture.ConnectionString);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Database_HasExactlyTheExpectedTables()
    {
        var tables = await _catalog.TablesAsync(Ct);

        // SPEC "Ma'lumotlar modeli": phone_verification_requests (step 3), step 4's tables, group_addresses (step 5) and alert_throttles (step 8) location_requests (step 9) step 17's three set tables and step 19's delivery_terms (the bonus tables kept one release as legacy_*) and step 19c's invoice_payment_orders included.
        // 21-qadam: cook_sites, cook_site_old_slugs, web_carts and cook_site_days.
        Assert.Equal(53, SchemaExpectations.Tables.Length);
        Assert.Equal(SchemaExpectations.Tables.Order(), tables.Order());
    }

    /// <summary>"Nasiya" is gone (2026-12-07): so is the table of its reminders.</summary>
    [Fact]
    public async Task DebtNotices_AreNotInAMigratedDatabase() => Assert.DoesNotContain("debt_notices", await _catalog.TablesAsync(Ct));

    [Fact]
    public void Migrations_AreInSyncWithModel()
    {
        using var db = fixture.CreateContext(cookId: null);

        Assert.False(db.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task Columns_UseOnlyAllowedNumericAndTimeTypes()
    {
        var columns = await _catalog.ColumnsAsync(Ct);
        var byName = columns.ToDictionary(c => $"{c.Table}.{c.Column}");
        var violations = new List<string>();

        foreach (var (name, column) in byName)
        {
            var km = SchemaExpectations.KmColumns.Contains(name) && column.Type is "numeric(4,1)" or "numeric(5,1)";
            if ((column.Type.StartsWith("numeric", StringComparison.Ordinal) && !km) || ForbiddenTypes.Contains(column.Type))
            {
                violations.Add($"{name} is {column.Type}");
            }

            CheckAllowList(name, column.Type, "double precision", SchemaExpectations.FloatColumns, violations);
            CheckAllowList(name, column.Type, "date", SchemaExpectations.DateColumns, violations);
            CheckAllowList(name, column.Type, "time without time zone", SchemaExpectations.TimeColumns, violations);
        }

        CheckExpectedType(byName, SchemaExpectations.MoneyColumns, "bigint", violations);
        CheckExpectedType(byName, SchemaExpectations.FloatColumns, "double precision", violations);
        CheckExpectedType(byName, SchemaExpectations.DateColumns, "date", violations);
        CheckExpectedType(byName, SchemaExpectations.TimeColumns, "time without time zone", violations);

        Assert.Empty(violations);
    }

    [Fact]
    public async Task EveryTable_HasCreatedAtTimestamptzWithNowDefault()
    {
        var columns = await _catalog.ColumnsAsync(Ct);
        var tables = await _catalog.TablesAsync(Ct);

        var violations = tables
            .Select(table => columns.SingleOrDefault(c => c.Table == table && c.Column == "created_at"))
            .Zip(tables)
            .Where(pair => pair.First is not { Type: "timestamp with time zone", Nullable: false, Default: "now()" })
            .Select(pair => $"{pair.Second}.created_at is {pair.First?.ToString() ?? "missing"}")
            .ToArray();

        Assert.Empty(violations);
    }

    [Fact]
    public async Task UniqueIndexes_AreExactlyTheExpectedOnes()
    {
        var unique = await _catalog.UniqueIndexesAsync(Ct);

        Assert.Equal(
            SchemaExpectations.UniqueIndexes.Select(Describe).Order(),
            unique.Select(Describe).Order());
    }

    [Fact]
    public async Task SpecIndexes_Exist()
    {
        var indexes = await _catalog.IndexesAsync(Ct);

        var missing = SchemaExpectations.SpecIndexes
            .Where(spec => !indexes.Any(index =>
                index.Table == spec.Table
                && index.Columns.Take(spec.LeadingColumns.Length).SequenceEqual(spec.LeadingColumns)))
            .Select(spec => $"{spec.Table}({string.Join(", ", spec.LeadingColumns)})")
            .ToArray();

        Assert.Empty(missing);
    }

    [Fact]
    public async Task PartialIndexes_AreExactlyTheExpectedOnes()
    {
        var partial = await _catalog.PartialIndexesAsync(Ct);

        Assert.Equal(
            SchemaExpectations.PartialIndexes.Select(index => $"{index.Table}({index.Columns}) WHERE {index.Predicate}").Order(),
            partial.Select(index => $"{index.Table}({index.Columns}) WHERE {index.Predicate}").Order());
    }

    private static string Describe(UniqueIndex index) =>
        $"{index.Table}({index.Columns})"
        + (index.Predicate is null ? string.Empty : $" WHERE {index.Predicate}")
        + (index.NullsNotDistinct ? " NULLS NOT DISTINCT" : string.Empty);

    private static void CheckAllowList(
        string name, string type, string restrictedType, string[] allowed, List<string> violations)
    {
        if (type == restrictedType && !allowed.Contains(name))
        {
            violations.Add($"{name} is {type} but is not in the allow-list");
        }
    }

    private static void CheckExpectedType(
        Dictionary<string, DbColumn> byName, string[] expected, string type, List<string> violations)
    {
        foreach (var name in expected)
        {
            if (!byName.TryGetValue(name, out var column))
            {
                violations.Add($"{name} is missing");
            }
            else if (column.Type != type)
            {
                violations.Add($"{name} is {column.Type}, expected {type}");
            }
        }
    }
}
