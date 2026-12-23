using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Preppa.Api.Tests.Customers;

/// <summary>
/// Looks for a person's values in the whole database: every column of every table is read as text, so jsonb, numbers and
/// arrays are looked through too, and a table or column added later is covered by itself.
/// </summary>
internal static class PersonalDataScan
{
    /// <param name="values">Plain letters and digits only: anything else may be written differently inside jsonb.</param>
    /// <param name="except">By table: rows that are not looked at, as an SQL condition.</param>
    /// <returns>Where a value was found, as <c>table.column: value</c>.</returns>
    public static async Task<List<string>> FindAsync(
        IServiceProvider services, IReadOnlyCollection<string> values, IReadOnlyDictionary<string, string>? except = null)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        Assert.All(values, value => Assert.Matches("^[A-Za-z0-9.]{6,}$", value));
        await using var connection = await services.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync(cancellationToken);

        var columns = new List<(string Table, string Column)>();
        await using (var catalog = new NpgsqlCommand(
            """
            SELECT c.relname, a.attname
            FROM pg_class c
            JOIN pg_namespace n ON n.oid = c.relnamespace
            JOIN pg_attribute a ON a.attrelid = c.oid
            WHERE n.nspname = 'public' AND c.relkind IN ('r', 'p', 'm') AND a.attnum > 0 AND NOT a.attisdropped
            ORDER BY c.relname, a.attnum
            """, connection))
        await using (var reader = await catalog.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                columns.Add((reader.GetString(0), reader.GetString(1)));
            }
        }

        var found = new List<string>();
        foreach (var table in columns.GroupBy(column => column.Table))
        {
            var rows = except is not null && except.TryGetValue(table.Key, out var condition) ? $" AND NOT ({condition})" : "";
            var sql = string.Join("\nUNION ALL\n", table.Select((column, index) => string.Create(CultureInfo.InvariantCulture,
                $"""SELECT DISTINCT {index}, wanted FROM "{table.Key}" row, unnest(@values) wanted WHERE row."{column.Column}"::text ILIKE '%' || wanted || '%'{rows}""")));
            await using var search = new NpgsqlCommand(sql, connection);
            search.Parameters.AddWithValue("values", values.ToArray());
            var names = table.Select(column => column.Column).ToList();
            await using var reader = await search.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                found.Add($"{table.Key}.{names[reader.GetInt32(0)]}: {reader.GetString(1)}");
            }
        }

        return found;
    }
}
