using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Tests.Tenancy;

namespace Oshpazim.Infrastructure.Tests;

internal static class DbAssert
{
    private static readonly MethodInfo ExistsMethod =
        typeof(DbAssert).GetMethod(nameof(ExistsCoreAsync), BindingFlags.NonPublic | BindingFlags.Static)!;

    /// <summary>
    /// Asserts that saving fails with the given PostgreSQL error (see <see cref="PostgresErrorCodes"/>),
    /// raised by <paramref name="constraint"/> when one is given.
    /// </summary>
    public static async Task<PostgresException> ViolatesAsync(string sqlState, Func<Task> save, string? constraint = null)
    {
        var exception = await Assert.ThrowsAsync<DbUpdateException>(save);
        var postgres = Assert.IsType<PostgresException>(exception.InnerException);
        Assert.Equal(sqlState, postgres.SqlState);
        if (constraint is not null)
        {
            Assert.Equal(constraint, postgres.ConstraintName);
        }

        return postgres;
    }

    /// <summary>Whether the row exists in the database, bypassing every query filter.</summary>
    public static Task<bool> ExistsIgnoringFiltersAsync(
        OshpazimDbContext db,
        EntityRef row,
        CancellationToken cancellationToken) =>
        (Task<bool>)ExistsMethod.MakeGenericMethod(row.Entity).Invoke(null, [db, row.Id, cancellationToken])!;

    private static Task<bool> ExistsCoreAsync<T>(OshpazimDbContext db, long id, CancellationToken cancellationToken)
        where T : class =>
        db.Set<T>().IgnoreQueryFilters().AnyAsync(entity => EF.Property<long>(entity, "Id") == id, cancellationToken);
}
