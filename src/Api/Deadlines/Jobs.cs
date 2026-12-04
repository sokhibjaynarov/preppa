using Hangfire;
using Hangfire.PostgreSql;
using Microsoft.Extensions.Options;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Deadlines;

public sealed class JobsOptions
{
    public const string SectionName = "Jobs";

    /// <summary>Hangfire storage and the recurring job list. Off in tests (they call the jobs themselves).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Run the Hangfire server (the workers) in this process.</summary>
    public bool RunServer { get; set; } = true;
}

/// <summary>
/// Hangfire (SPEC "Texnologiyalar": recurring jobs, retries, own dashboard, no Redis) with its tables in PostgreSQL
/// (schema <c>hangfire</c>). Recurring jobs, in UTC (Tashkent is a fixed +05:00): CloseDeadlines and DeadlineReminders
/// every minute, CleanupExpiredLinks at 04:00 Tashkent. The scheduler polls every 5 s, so a minute job starts within
/// seconds of its minute. The dashboard comes with the owner panel (step 8, owner only).
/// </summary>
public static class Jobs
{
    public static readonly TimeSpan SchedulePollingInterval = TimeSpan.FromSeconds(5);

    public static IServiceCollection AddOshpazimJobs(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<DeadlineSummary>();
        services.AddScoped<CookNotifications>();
        services.AddScoped<DueMenus>();
        services.AddSingleton<CloseDeadlinesJob>();
        services.AddSingleton<DeadlineRemindersJob>();
        services.AddScoped<CleanupExpiredLinksJob>();

        services.AddOptions<JobsOptions>().BindConfiguration(JobsOptions.SectionName);
        var options = configuration.GetSection(JobsOptions.SectionName).Get<JobsOptions>() ?? new JobsOptions();
        if (!options.Enabled)
        {
            return services;
        }

        services.AddHangfire((serviceProvider, config) => config
            .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
            .UseSimpleAssemblyNameTypeSerializer()
            .UseRecommendedSerializerSettings()
            .UsePostgreSqlStorage(
                bootstrap => bootstrap.UseNpgsqlConnection(
                    serviceProvider.GetRequiredService<IOptions<ConnectionStringOptions>>().Value.Postgres),
                new PostgreSqlStorageOptions { SchemaName = "hangfire", PrepareSchemaIfNecessary = true }));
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
}

/// <summary>Adds or updates the recurring jobs when the app starts (after the migrations ran).</summary>
public sealed class RecurringJobsRegistrar(IRecurringJobManager jobs) : IHostedService
{
    /// <summary>04:00 Asia/Tashkent (+05:00) is 23:00 UTC.</summary>
    public const string CleanupCron = "0 23 * * *";

    public Task StartAsync(CancellationToken cancellationToken)
    {
        var utc = new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc };
        jobs.AddOrUpdate<CloseDeadlinesJob>(CloseDeadlinesJob.Id, job => job.RunAsync(CancellationToken.None), Cron.Minutely(), utc);
        jobs.AddOrUpdate<DeadlineRemindersJob>(DeadlineRemindersJob.Id, job => job.RunAsync(CancellationToken.None), Cron.Minutely(), utc);
        jobs.AddOrUpdate<CleanupExpiredLinksJob>(CleanupExpiredLinksJob.Id, job => job.RunAsync(CancellationToken.None), CleanupCron, utc);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
