using Microsoft.EntityFrameworkCore;
using static Preppa.Api.Tests.Owner.StatsSeed;

namespace Preppa.Api.Tests.Seed;

/// <summary>
/// The database refuses some inserts into one table while this lives: a trigger limited to the test's own rows, so
/// parallel tests are untouched. Test-only DDL: the table and the condition are written in the test, never input.
/// </summary>
internal sealed class RefusedInserts : IAsyncDisposable
{
    private readonly IServiceProvider _services;
    private readonly string _table;
    private readonly string _name = "refuse_" + Guid.NewGuid().ToString("N");

    private RefusedInserts(IServiceProvider services, string table)
    {
        _services = services;
        _table = table;
    }

    /// <param name="when">The refused rows, in SQL: <c>NEW.cook_id = 5</c>.</param>
    public static async Task<RefusedInserts> IntoAsync(IServiceProvider services, string table, string when)
    {
        var refused = new RefusedInserts(services, table);
        var name = refused._name;
        await refused.ExecuteAsync(
            $"CREATE FUNCTION {name}() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'refused by the test'; END $$; "
            + $"CREATE TRIGGER {name} BEFORE INSERT ON {table} FOR EACH ROW WHEN ({when}) EXECUTE FUNCTION {name}();");
        return refused;
    }

    public async ValueTask DisposeAsync() => await ExecuteAsync($"DROP TRIGGER {_name} ON {_table}; DROP FUNCTION {_name}();");

    private Task<int> ExecuteAsync(string sql) => WithDbAsync(_services, db => db.Database.ExecuteSqlRawAsync(sql, CancellationToken.None));
}
