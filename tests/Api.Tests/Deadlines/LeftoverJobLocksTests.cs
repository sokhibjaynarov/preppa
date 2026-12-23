using Hangfire;
using Hangfire.Common;
using Hangfire.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Preppa.Api.Deadlines;

namespace Preppa.Api.Tests.Deadlines;

/// <summary>
/// A Hangfire lock is a row that nobody owns: a killed process leaves it behind. The next start must not fail on it nor
/// wait for it to expire, and must leave alone the locks of a process that is alive. Each test has a database of its own:
/// on the shared one every other test host with jobs would be "another process".
/// </summary>
[Collection(HangfireGlobalState.Name)]
public sealed class LeftoverJobLocksTests(ApiPostgresFixture fixture)
{
    /// <summary>The scheduler's own lock: while it stands, no recurring job starts.</summary>
    private const string SchedulerLock = "recurring-jobs:lock";

    /// <summary>The lock of one recurring job: the scheduler takes it, and so does the registration of the job.</summary>
    private static readonly string JobLock = $"lock:recurring-job:{CloseDeadlinesJob.Id}";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Start_AfterAKilledProcess_TakesItsLocksAway()
    {
        var database = await NewDatabaseAsync();
        await using var killed = Host(database);
        using var storage = killed.Services.GetRequiredService<JobStorage>().GetConnection();
        _ = storage.AcquireDistributedLock(SchedulerLock, TimeSpan.FromSeconds(1));
        _ = storage.AcquireDistributedLock(JobLock, TimeSpan.FromSeconds(1));

        // What PostgreSQL sees of a killed process: its sessions end and it gives nothing back.
        await EndSessionsAsync(database);
        var left = await LocksAsync(database);
        Assert.Equal([$"hangfire:{JobLock}", $"hangfire:{SchedulerLock}"], left.Keys.Order(StringComparer.Ordinal));

        await using var next = Host(database, runServer: true);
        var hosted = next.Services.GetServices<IHostedService>().Select(service => service.GetType().Name).ToList(); // starts it

        // Its own server takes and gives back the same locks all the time: the killed process's are told by their time.
        var now = await LocksAsync(database);
        Assert.DoesNotContain(left, row => now.TryGetValue(row.Key, out var acquired) && acquired == row.Value);

        // The order that makes it right: a server of its own that already ran would have locks of its own here.
        Assert.InRange(hosted.IndexOf(nameof(LeftoverJobLocks)), 0, hosted.IndexOf("BackgroundJobServerHostedService") - 1);
        Assert.True(hosted.IndexOf(nameof(LeftoverJobLocks)) < hosted.IndexOf(nameof(RecurringJobsRegistrar)));
    }

    /// <summary>Two processes on one database: a developer's second one, or a start that overlaps with the old process.</summary>
    [Fact]
    public async Task Start_BesideALivingProcess_LeavesItsLocks()
    {
        var database = await NewDatabaseAsync();
        await using var working = Host(database);
        using var storage = working.Services.GetRequiredService<JobStorage>().GetConnection();
        using var held = storage.AcquireDistributedLock("NightlyBackupJob.RunAsync", TimeSpan.FromSeconds(1));
        var before = await LocksAsync(database);

        await using var second = Host(database);
        _ = second.Services;

        Assert.Equal(before, await LocksAsync(database));
    }

    /// <summary>PostgreSQL restarted under a living API: Hangfire gives nothing back over a broken connection.</summary>
    [Fact]
    public async Task SchedulerLock_OfALostConnection_GoesAfterFiveMinutes_AJobsOwnLockStays()
    {
        const string running = "NightlyBackupJob.RunAsync"; // a job may hold its own for much longer
        var database = await NewDatabaseAsync();
        await using var host = Host(database);
        var locks = host.Services.GetServices<IHostedService>().OfType<LeftoverJobLocks>().Single();
        using (var storage = host.Services.GetRequiredService<JobStorage>().GetConnection())
        using (storage.AcquireDistributedLock(SchedulerLock, TimeSpan.FromSeconds(1)))
        using (storage.AcquireDistributedLock(JobLock, TimeSpan.FromSeconds(1)))
        using (storage.AcquireDistributedLock(running, TimeSpan.FromSeconds(1)))
        {
            await EndSessionsAsync(database);
        }

        await locks.RemoveOldSchedulerLocksAsync(Ct);
        Assert.Equal([$"hangfire:{running}", $"hangfire:{JobLock}", $"hangfire:{SchedulerLock}"], await NamesAsync()); // still young

        await ExecuteAsync(database, "UPDATE hangfire.lock SET acquired = acquired - interval '5 minutes'");
        await locks.RemoveOldSchedulerLocksAsync(Ct);
        Assert.Equal([$"hangfire:{running}"], await NamesAsync());

        async Task<IEnumerable<string>> NamesAsync() => (await LocksAsync(database)).Keys.Order(StringComparer.Ordinal);
    }

    /// <summary>The API is worth more than one job's schedule, which is in the storage since the last start anyway.</summary>
    [Fact]
    public async Task ALockThatDoesNotComeFree_StopsNeitherTheStartNorTheOtherJobs()
    {
        var jobs = new JobsWithALock(RecurringJobsRegistrar.Removed[0], CloseDeadlinesJob.Id);
        var logs = new CapturingLoggerProvider();
        using var loggers = LoggerFactory.Create(builder => builder.AddProvider(logs));

        await new RecurringJobsRegistrar(jobs, loggers.CreateLogger<RecurringJobsRegistrar>()).StartAsync(Ct);

        Assert.DoesNotContain(CloseDeadlinesJob.Id, jobs.Registered);
        Assert.Contains(DeadlineRemindersJob.Id, jobs.Registered);
        Assert.Contains(Preppa.Api.Backups.NightlyBackupJob.Id, jobs.Registered);
        var told = logs.Entries.Where(entry => entry.StartsWith("[Error]", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, told.Count);
        Assert.Contains(told, entry => entry.Contains(CloseDeadlinesJob.Id, StringComparison.Ordinal));
    }

    private static ApiFactory Host(string database, bool runServer = false) => new(database, new Dictionary<string, string?>
    {
        ["Database:ApplyMigrationsOnStartup"] = "true",
        ["Jobs:Enabled"] = "true",
        ["Jobs:RunServer"] = runServer ? "true" : "false",
    });

    /// <summary>Without pooling: a host's sessions end with their use, as a process's do with the process.</summary>
    private async Task<string> NewDatabaseAsync()
    {
        var name = $"locks_{Guid.NewGuid():N}";
        await ExecuteAsync(fixture.ConnectionString, $"CREATE DATABASE {name}");
        return new NpgsqlConnectionStringBuilder(fixture.ConnectionString) { Database = name, Pooling = false }.ConnectionString;
    }

    private static async Task<Dictionary<string, DateTime>> LocksAsync(string database)
    {
        await using var connection = new NpgsqlConnection(database);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand("SELECT resource, acquired FROM hangfire.lock", connection);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var locks = new Dictionary<string, DateTime>();
        while (await reader.ReadAsync(Ct))
        {
            locks.Add(reader.GetString(0), reader.GetDateTime(1));
        }

        return locks;
    }

    private static Task EndSessionsAsync(string database) => ExecuteAsync(
        database, "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = current_database() AND pid <> pg_backend_pid()");

    private static async Task ExecuteAsync(string database, string sql)
    {
        await using var connection = new NpgsqlConnection(database);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Ct);
    }

    /// <summary>Hangfire's manager when the locks of some jobs are taken for longer than it waits (15 seconds).</summary>
    private sealed class JobsWithALock(params string[] locked) : IRecurringJobManager
    {
        public List<string> Registered { get; } = [];

        public void AddOrUpdate(string recurringJobId, Job job, string cronExpression, RecurringJobOptions options)
        {
            Wait(recurringJobId);
            Registered.Add(recurringJobId);
        }

        public void RemoveIfExists(string recurringJobId) => Wait(recurringJobId);

        public void Trigger(string recurringJobId) => throw new NotSupportedException();

        private void Wait(string id)
        {
            if (locked.Contains(id))
            {
                throw new DistributedLockTimeoutException($"lock:recurring-job:{id}");
            }
        }
    }
}
