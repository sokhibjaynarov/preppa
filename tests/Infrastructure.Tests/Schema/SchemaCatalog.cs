using Npgsql;

namespace Oshpazim.Infrastructure.Tests.Schema;

public sealed record DbColumn(string Table, string Column, string Type, bool Nullable, string? Default);

public sealed record DbIndex(string Table, string[] Columns);

/// <summary>Reads the real schema from pg_catalog (covers tables and materialized views).</summary>
public sealed class SchemaCatalog(string connectionString)
{
    private const string UserRelations = """
        n.nspname = 'public' AND c.relname NOT LIKE '\_\_EF%'
        """;

    public async Task<IReadOnlyList<string>> TablesAsync(CancellationToken cancellationToken)
    {
        var sql = $"""
            SELECT c.relname
            FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE c.relkind = 'r' AND {UserRelations}
            """;
        return await QueryAsync(sql, reader => reader.GetString(0), cancellationToken);
    }

    public async Task<IReadOnlyList<DbColumn>> ColumnsAsync(CancellationToken cancellationToken)
    {
        var sql = $"""
            SELECT c.relname, a.attname, format_type(a.atttypid, a.atttypmod), NOT a.attnotnull,
                   pg_get_expr(d.adbin, d.adrelid)
            FROM pg_attribute a
            JOIN pg_class c ON c.oid = a.attrelid
            JOIN pg_namespace n ON n.oid = c.relnamespace
            LEFT JOIN pg_attrdef d ON d.adrelid = a.attrelid AND d.adnum = a.attnum
            WHERE c.relkind IN ('r', 'm') AND a.attnum > 0 AND NOT a.attisdropped AND {UserRelations}
            """;
        return await QueryAsync(
            sql,
            reader => new DbColumn(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetBoolean(3),
                reader.IsDBNull(4) ? null : reader.GetString(4)),
            cancellationToken);
    }

    /// <summary>Unique indexes and unique constraints, primary keys excluded.</summary>
    public async Task<IReadOnlyList<UniqueIndex>> UniqueIndexesAsync(CancellationToken cancellationToken)
    {
        var sql = $"""
            SELECT c.relname,
                   array_to_string(ARRAY(
                       SELECT pg_get_indexdef(i.indexrelid, k, true)
                       FROM generate_series(1, i.indnkeyatts) k ORDER BY k), ', '),
                   pg_get_expr(i.indpred, i.indrelid, true),
                   i.indnullsnotdistinct
            FROM pg_index i
            JOIN pg_class c ON c.oid = i.indrelid
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE i.indisunique AND NOT i.indisprimary AND {UserRelations}
            """;
        return await QueryAsync(
            sql,
            reader => new UniqueIndex(
                reader.GetString(0),
                reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetString(2),
                reader.GetBoolean(3)),
            cancellationToken);
    }

    /// <summary>Non-unique partial indexes with their key columns and predicate.</summary>
    public async Task<IReadOnlyList<PartialIndex>> PartialIndexesAsync(CancellationToken cancellationToken)
    {
        var sql = $"""
            SELECT c.relname,
                   array_to_string(ARRAY(
                       SELECT pg_get_indexdef(i.indexrelid, k, true)
                       FROM generate_series(1, i.indnkeyatts) k ORDER BY k), ', '),
                   pg_get_expr(i.indpred, i.indrelid, true)
            FROM pg_index i
            JOIN pg_class c ON c.oid = i.indrelid
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE NOT i.indisunique AND i.indpred IS NOT NULL AND {UserRelations}
            """;
        return await QueryAsync(
            sql,
            reader => new PartialIndex(reader.GetString(0), reader.GetString(1), reader.GetString(2)),
            cancellationToken);
    }

    /// <summary>Non-partial indexes with their key columns in order.</summary>
    public async Task<IReadOnlyList<DbIndex>> IndexesAsync(CancellationToken cancellationToken)
    {
        var sql = $"""
            SELECT c.relname,
                   ARRAY(SELECT pg_get_indexdef(i.indexrelid, k, true)
                         FROM generate_series(1, i.indnkeyatts) k ORDER BY k)
            FROM pg_index i
            JOIN pg_class c ON c.oid = i.indrelid
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE i.indpred IS NULL AND {UserRelations}
            """;
        return await QueryAsync(
            sql,
            reader => new DbIndex(reader.GetString(0), reader.GetFieldValue<string[]>(1)),
            cancellationToken);
    }

    private async Task<IReadOnlyList<T>> QueryAsync<T>(
        string sql,
        Func<NpgsqlDataReader, T> map,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        var rows = new List<T>();
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(map(reader));
        }

        return rows;
    }
}
