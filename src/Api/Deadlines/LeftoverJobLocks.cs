using Hangfire;
using Npgsql;

namespace Preppa.Api.Deadlines;

/// <summary>
/// Takes away Hangfire's locks that nobody holds any more.
/// <para>
/// A lock is a row of <c>hangfire.lock</c> that says when it was taken, not by whom, and Hangfire respects it until it is
/// <c>DistributedLockTimeout</c> old (<see cref="Jobs.StorageOptions"/>). That long the job it belongs to does not run; a
/// lock of the scheduler stops every recurring job, closing the menus at their deadline included, without a word in the log.
/// </para>
/// <para>
/// A killed process (out of memory, power) leaves its locks behind: they go at the next start, before this process's own
/// server and registrations. PostgreSQL knows who is left, for a session ends with its process, and each process gives its
/// Hangfire sessions a name of its own (<see cref="Jobs.NewConnectionName"/>). Production runs one API and stops it before
/// the next one starts, so there every lock found at a start is a leftover. While another process works on the same
/// database (a developer's second one, a start that overlaps with the old process) its locks are in use: all of them stay.
/// </para>
/// <para>
/// A living process leaves a lock behind when it loses the database while it holds it (PostgreSQL restarted). The
/// scheduler holds its locks for a moment, and waits a minute at most for one that is taken: older ones go every minute.
/// </para>
/// </summary>
/// <param name="connectionName">The name of this process's Hangfire sessions.</param>
/// <param name="storage">Creates the table, on a new database too, before any hosted service starts.</param>
public sealed class LeftoverJobLocks(
    string connectionName,
    JobStorage storage,
    NpgsqlDataSource dataSource,
    ILogger<LeftoverJobLocks> logger) : BackgroundService
{
    public static readonly TimeSpan SchedulerLockLimit = TimeSpan.FromMinutes(5);

    private const string OfAnEarlierProcess = $"""
        DELETE FROM {Jobs.Schema}.lock
        WHERE NOT EXISTS (
            SELECT 1 FROM pg_stat_activity
            WHERE datname = current_database() AND starts_with(application_name, @prefix) AND application_name <> @own)
        RETURNING resource
        """;

    private const string OfTheScheduler = $"""
        DELETE FROM {Jobs.Schema}.lock
        WHERE acquired < @before
          AND (resource = '{Jobs.Schema}:recurring-jobs:lock' OR starts_with(resource, '{Jobs.Schema}:lock:recurring-job:'))
        RETURNING resource
        """;

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        await RemoveAsync(
            OfAnEarlierProcess, [new("prefix", Jobs.ConnectionNamePrefix), new("own", connectionName)], cancellationToken);
        await base.StartAsync(cancellationToken);
    }

    public Task RemoveOldSchedulerLocksAsync(CancellationToken cancellationToken) =>
        RemoveAsync(OfTheScheduler, [new("before", DateTime.UtcNow - SchedulerLockLimit)], cancellationToken);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await RemoveOldSchedulerLocksAsync(stoppingToken);
        }
    }

    private async Task RemoveAsync(string sql, NpgsqlParameter[] parameters, CancellationToken cancellationToken)
    {
        try
        {
            await using var command = dataSource.CreateCommand(sql);
            command.Parameters.AddRange(parameters);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            var removed = new List<string>();
            while (await reader.ReadAsync(cancellationToken))
            {
                removed.Add(reader.GetString(0));
            }

            if (removed.Count > 0)
            {
                logger.LogWarning("Removed job locks that nobody holds any more: {Locks}", string.Join(", ", removed));
            }
        }
        catch (NpgsqlException exception)
        {
            // Tidying up is no reason not to start: what is left behind expires.
            logger.LogWarning(exception, "Job locks that nobody holds could not be removed from {Storage}", storage);
        }
    }
}
