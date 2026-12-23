using System.Linq.Expressions;
using Hangfire;
using Hangfire.PostgreSql;
using Hangfire.Storage;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Preppa.Api.Owner;
using Preppa.Api.Telegram.Outbox;
using Preppa.Infrastructure.Backups;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Api.Deadlines;

public sealed class JobsOptions
{
    public const string SectionName = "Jobs";

    /// <summary>Hangfire storage and the recurring job list. Off in tests (they call the jobs themselves).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Run the Hangfire server (the workers) in this process.</summary>
    public bool RunServer { get; set; } = true;

    /// <summary>
    /// Hangfire's own connection pool (its storage opens connections from the connection string, apart from the API's
    /// data source). Production: API 16 + Hangfire 8 under <c>max_connections = 40</c> (SPEC "Production deploy").
    /// </summary>
    public int MaxPoolSize { get; set; } = 8;
}

/// <summary>
/// Hangfire (SPEC "Texnologiyalar": recurring jobs, retries, own dashboard, no Redis) with its tables in PostgreSQL
/// (schema <c>hangfire</c>). Recurring jobs, in UTC (Tashkent is a fixed +05:00): CloseDeadlines, DeadlineReminders
/// and NightlyOwnerReport (sends once its configured time has come) every minute, RefreshStatsView and
/// WebhookHealthCheck every 5 minutes, CleanupExpiredLinks at 04:00 and CleanupBotHistory at 04:15 Tashkent, GenerateInvoices daily at 03:00 and TrialAndDueChecks daily at 09:00 Tashkent (step 11), NightlyBackup daily at 03:30 Tashkent and ResourceCheck every 5 minutes (Production deploy). The scheduler polls every 5 s, so a
/// minute job starts within seconds of its minute. The dashboard is at <c>/api/admin/hangfire</c>, owner only
/// (<see cref="Admin.HangfireDashboard"/>).
/// </summary>
public static class Jobs
{
    /// <summary>The schema of Hangfire's own tables.</summary>
    public const string Schema = "hangfire";

    /// <summary>How the PostgreSQL sessions of every process that uses Hangfire begin their name.</summary>
    public const string ConnectionNamePrefix = "preppa-jobs-";

    public static readonly TimeSpan SchedulePollingInterval = TimeSpan.FromSeconds(5);

    public static IServiceCollection AddPreppaJobs(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<DeadlineSummary>();
        services.AddScoped<CookNotifications>();
        services.AddScoped<DueMenus>();
        services.AddSingleton<CloseDeadlinesJob>();
        services.AddSingleton<DeadlineRemindersJob>();
        services.AddScoped<CleanupExpiredLinksJob>();
        services.AddScoped<CleanupBotHistoryJob>();
        services.AddScoped<PurgeExpiredReceiptsJob>();
        services.AddScoped<ReceiptDeletionsJob>();
        services.AddSingleton<Receipts.ReceiptStoreCheckJob>();
        services.AddScoped<Billing.BillingMessages>();
        services.AddScoped<Billing.InvoiceActions>();
        services.AddSingleton<Billing.InvoiceGenerator>();
        services.AddSingleton<Billing.GenerateInvoicesJob>();
        services.AddSingleton<Billing.TrialAndDueChecks>();
        services.AddSingleton<Billing.TrialAndDueChecksJob>();
        services.AddSingleton<Billing.Online.WlcmReconcileJob>();
        services.AddPreppaBackups();
        services.AddSingleton<Backups.NightlyBackupJob>();
        services.AddOptions<Monitoring.ResourceCheckOptions>().BindConfiguration(Monitoring.ResourceCheckOptions.SectionName);
        services.TryAddSingleton<Monitoring.IServerResources, Monitoring.HostResources>();
        services.AddSingleton<Monitoring.ResourceCheckJob>();

        services.AddOptions<JobsOptions>().BindConfiguration(JobsOptions.SectionName);
        var options = configuration.GetSection(JobsOptions.SectionName).Get<JobsOptions>() ?? new JobsOptions();
        if (!options.Enabled)
        {
            return services;
        }

        var connectionName = NewConnectionName();
        services.AddHangfire((serviceProvider, config) => config
            .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
            .UseSimpleAssemblyNameTypeSerializer()
            .UseRecommendedSerializerSettings()
            .UsePostgreSqlStorage(
                bootstrap => bootstrap.UseNpgsqlConnection(HangfireConnectionString(
                    serviceProvider.GetRequiredService<IOptions<ConnectionStringOptions>>().Value.Postgres, options.MaxPoolSize, connectionName)),
                StorageOptions()));

        // Before the server: hosted services start in this order, so this process holds no lock yet.
        services.AddHostedService(serviceProvider => ActivatorUtilities.CreateInstance<LeftoverJobLocks>(serviceProvider, connectionName));
        if (options.RunServer)
        {
            services.AddHangfireServer(server =>
            {
                server.SchedulePollingInterval = SchedulePollingInterval;
                server.WorkerCount = 4;
            });
        }

        services.AddHostedService<RecurringJobsRegistrar>();
        return services;
    }

    /// <summary>
    /// Hangfire's tables and two limits that keep a long job from being started again beside itself. By default a job is
    /// hidden from the other workers for 30 minutes after it was taken and its <c>DisableConcurrentExecution</c> lock is
    /// good for 10; a run longer than that gets a twin.
    /// </summary>
    public static PostgreSqlStorageOptions StorageOptions() => new()
    {
        SchemaName = Schema,
        PrepareSchemaIfNecessary = true,
        // A running job renews its invisibility (every fifth of it), so it may take as long as it needs. Five minutes is
        // how long a job of a process that died waits to be taken again; the minute jobs have run anew long before.
        UseSlidingInvisibilityTimeout = true,
        InvisibilityTimeout = TimeSpan.FromMinutes(5),
        // Nothing renews the lock: a run that waits for it deletes it once it is this old. So it is longer than the longest
        // job, the nightly backup (a dump, a copy, an R2 upload of up to three attempts of 10 minutes). A lock whose holder
        // is gone does not stand in the way that long: LeftoverJobLocks takes it away.
        DistributedLockTimeout = TimeSpan.FromHours(1),
    };

    /// <summary>A name for one process's Hangfire sessions: <see cref="LeftoverJobLocks"/> tells by it whether another process is alive.</summary>
    public static string NewConnectionName() => $"{ConnectionNamePrefix}{Guid.NewGuid():N}";

    /// <summary>The connection string for Hangfire's storage: its pool capped at <paramref name="maxPoolSize"/>, its sessions named.</summary>
    public static string HangfireConnectionString(string connectionString, int maxPoolSize, string connectionName) =>
        new Npgsql.NpgsqlConnectionStringBuilder(connectionString) { MaxPoolSize = maxPoolSize, ApplicationName = connectionName }.ConnectionString;
}

/// <summary>Adds or updates the recurring jobs when the app starts (after the migrations ran).</summary>
public sealed class RecurringJobsRegistrar(IRecurringJobManager jobs, ILogger<RecurringJobsRegistrar> logger) : IHostedService
{
    /// <summary>04:00 Asia/Tashkent (+05:00) is 23:00 UTC.</summary>
    public const string CleanupCron = "0 23 * * *";

    public const string EveryFiveMinutes = "*/5 * * * *";

    /// <summary>Recurring jobs that no longer exist: removed on start, so the scheduler stops calling a missing type.</summary>
    public static readonly string[] Removed = ["debt-reminders"];

    public Task StartAsync(CancellationToken cancellationToken)
    {
        foreach (var id in Removed)
        {
            // The weekly debt reminder went with credit ("nasiya", 2026-12-07).
            UnlessLocked(id, () => jobs.RemoveIfExists(id));
        }

        AddOrUpdate<CloseDeadlinesJob>(CloseDeadlinesJob.Id, job => job.RunAsync(CancellationToken.None), Cron.Minutely());
        AddOrUpdate<DeadlineRemindersJob>(DeadlineRemindersJob.Id, job => job.RunAsync(CancellationToken.None), Cron.Minutely());
        AddOrUpdate<CleanupExpiredLinksJob>(CleanupExpiredLinksJob.Id, job => job.RunAsync(CancellationToken.None), CleanupCron);
        AddOrUpdate<CleanupBotHistoryJob>(CleanupBotHistoryJob.Id, job => job.RunAsync(CancellationToken.None), CleanupBotHistoryJob.Cron);
        AddOrUpdate<NightlyOwnerReportJob>(NightlyOwnerReportJob.Id, job => job.RunAsync(CancellationToken.None), Cron.Minutely());
        AddOrUpdate<RefreshStatsViewJob>(RefreshStatsViewJob.Id, job => job.RunAsync(CancellationToken.None), EveryFiveMinutes);
        AddOrUpdate<Billing.GenerateInvoicesJob>(
            Billing.GenerateInvoicesJob.Id, job => job.RunAsync(CancellationToken.None), Billing.GenerateInvoicesJob.Cron);
        AddOrUpdate<Billing.TrialAndDueChecksJob>(
            Billing.TrialAndDueChecksJob.Id, job => job.RunAsync(CancellationToken.None), Billing.TrialAndDueChecksJob.Cron);
        AddOrUpdate<WebhookHealthCheckJob>(WebhookHealthCheckJob.Id, job => job.RunAsync(CancellationToken.None), EveryFiveMinutes);
        AddOrUpdate<PurgeExpiredReceiptsJob>(PurgeExpiredReceiptsJob.Id, job => job.RunAsync(CancellationToken.None), PurgeExpiredReceiptsJob.Cron);
        AddOrUpdate<ReceiptDeletionsJob>(ReceiptDeletionsJob.Id, job => job.RunAsync(CancellationToken.None), ReceiptDeletionsJob.Cron);
        AddOrUpdate<Receipts.ReceiptStoreCheckJob>(
            Receipts.ReceiptStoreCheckJob.Id, job => job.RunAsync(CancellationToken.None), Receipts.ReceiptStoreCheckJob.Cron);
        AddOrUpdate<Billing.Online.WlcmReconcileJob>(
            Billing.Online.WlcmReconcileJob.Id, job => job.RunAsync(CancellationToken.None), Billing.Online.WlcmReconcileJob.Cron);
        AddOrUpdate<Backups.NightlyBackupJob>(
            Backups.NightlyBackupJob.Id, job => job.RunAsync(CancellationToken.None), Backups.NightlyBackupJob.Cron);
        AddOrUpdate<Monitoring.ResourceCheckJob>(
            Monitoring.ResourceCheckJob.Id, job => job.RunAsync(CancellationToken.None), Monitoring.ResourceCheckJob.Cron);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private void AddOrUpdate<TJob>(string id, Expression<Func<TJob, Task>> run, string cron) =>
        UnlessLocked(id, () => jobs.AddOrUpdate(id, run, cron, new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc }));

    /// <summary>
    /// Hangfire waits 15 seconds for the job's lock. One that does not come free (<see cref="LeftoverJobLocks"/> says when
    /// that can be) leaves the job as the last start registered it; an API that does not start would be worse.
    /// </summary>
    private void UnlessLocked(string id, Action change)
    {
        try
        {
            change();
        }
        catch (DistributedLockTimeoutException exception)
        {
            logger.LogError(exception, "The recurring job {JobId} is locked: it stays as the last start registered it", id);
        }
    }
}
