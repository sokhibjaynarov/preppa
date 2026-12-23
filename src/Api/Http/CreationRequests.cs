using Microsoft.EntityFrameworkCore;
using Npgsql;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Api.Http;

/// <summary>
/// Something new was saved and the answer was lost on the way: the form still stands there and sends the same request id
/// again. An endpoint looks for the row of that id first, before the limits (that row may have filled the last place), and
/// saves a new one here; the unique index on the id decides between two at once. A page of an older release sends no id:
/// each of its requests makes a row.
/// </summary>
internal static class CreationRequests
{
    /// <summary>
    /// Saves the new row. False: the row of the same request came first. Nothing is saved then, the open transaction is
    /// rolled back and nothing is tracked any more, so that row can be found and answered.
    /// </summary>
    public static async Task<bool> SaveNewAsync(PreppaDbContext db, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } refused
            && refused.ConstraintName?.EndsWith("client_request_id", StringComparison.Ordinal) == true)
        {
            if (db.Database.CurrentTransaction is { } transaction)
            {
                await transaction.RollbackAsync(CancellationToken.None);
            }

            db.ChangeTracker.Clear();
            return false;
        }
    }

    /// <summary>The refusal of an id that is no id: every form would share it.</summary>
    public static void Check(Guid? requestId, Dictionary<string, string[]> errors)
    {
        if (requestId == Guid.Empty)
        {
            errors["clientRequestId"] = ["A random UUID, or none."];
        }
    }
}
