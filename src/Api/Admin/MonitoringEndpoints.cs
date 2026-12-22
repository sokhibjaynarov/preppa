using Hangfire;
using Hangfire.Storage;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Auth;
using Preppa.Api.Telegram.Outbox;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Api.Admin;

/// <param name="CookId">Null for the platform bot.</param>
public sealed record WebhookMonitorDto(
    long BotId,
    DateTimeOffset CheckedAt,
    int PendingUpdateCount,
    DateTimeOffset? LastErrorAt,
    string? LastErrorMessage,
    bool UrlMatches,
    string? CheckError,
    string? BotUsername,
    long? CookId,
    string? CookName);

public sealed record RecurringJobDto(
    string Id,
    string? Cron,
    DateTimeOffset? LastRunAt,
    string? LastState,
    DateTimeOffset? NextRunAt,
    string? LastError);

/// <param name="Available">False when Hangfire does not run in this process (tests, Jobs:Enabled=false).</param>
public sealed record JobsDto(bool Available, IReadOnlyList<RecurringJobDto> Items);

public sealed record MonitoringResponse(IReadOnlyList<WebhookMonitorDto> Webhooks, OutboxState Outbox, JobsDto Jobs);

/// <summary>
/// The "Texnik monitoring" page (SPEC: support may see it): the latest webhook check of every bot, the queue of bot
/// messages and the recurring jobs with their last state. The Hangfire dashboard itself stays owner only.
/// </summary>
public static class MonitoringEndpoints
{
    private const int MaxErrorLength = 300;

    private static readonly string[] Filters = [TenantFilter.Name];

    public static IEndpointRouteBuilder MapMonitoringEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGroup("/api/admin").RequireAuthorization(Policies.Admin).MapGet("monitoring", GetAsync);
        return endpoints;
    }

    private static async Task<MonitoringResponse> GetAsync(
        PreppaDbContext db, IServiceProvider services, TimeProvider time, CancellationToken cancellationToken)
    {
        var rows = await db.WebhookChecks.AsNoTracking()
            .OrderBy(check => check.CookId != null).ThenBy(check => check.BotId)
            .Select(check => new
            {
                Check = check,
                BotUsername = db.CookBots.IgnoreQueryFilters(Filters).Where(bot => bot.BotId == check.BotId).Select(bot => bot.Username).FirstOrDefault(),
                CookName = db.Cooks.IgnoreQueryFilters(Filters).Where(cook => cook.Id == check.CookId).Select(cook => cook.DisplayName).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);
        var webhooks = rows.Select(row =>
        {
            var dto = WebhookCheckDto.From(row.Check);
            return new WebhookMonitorDto(
                dto.BotId, dto.CheckedAt, dto.PendingUpdateCount, dto.LastErrorAt, dto.LastErrorMessage, dto.UrlMatches, dto.CheckError,
                row.BotUsername, row.Check.CookId, row.CookName);
        }).ToList();
        return new MonitoringResponse(webhooks, await OutboxQueue.StateAsync(db, time.GetUtcNow(), cancellationToken), ReadJobs(services));
    }

    private static JobsDto ReadJobs(IServiceProvider services)
    {
        var storage = services.GetService<JobStorage>();
        if (storage is null)
        {
            return new JobsDto(false, []);
        }

        try
        {
            using var connection = storage.GetConnection();
            var monitoring = storage.GetMonitoringApi();
            var items = connection.GetRecurringJobs()
                .OrderBy(job => job.Id, StringComparer.Ordinal)
                .Select(job => new RecurringJobDto(
                    job.Id,
                    job.Cron,
                    job.LastExecution is { } last ? new DateTimeOffset(DateTime.SpecifyKind(last, DateTimeKind.Utc)) : null,
                    job.LastJobState,
                    job.NextExecution is { } next ? new DateTimeOffset(DateTime.SpecifyKind(next, DateTimeKind.Utc)) : null,
                    string.Equals(job.LastJobState, "Failed", StringComparison.Ordinal) ? LastError(monitoring, job.LastJobId) : null))
                .ToList();
            return new JobsDto(true, items);
        }
        catch (Exception)
        {
            return new JobsDto(false, []);
        }
    }

    private static string? LastError(IMonitoringApi monitoring, string? jobId)
    {
        if (jobId is null)
        {
            return null;
        }

        var details = monitoring.JobDetails(jobId);
        var failed = details?.History.FirstOrDefault(state => state.StateName == "Failed");
        var message = failed is null
            ? null
            : failed.Data.TryGetValue("ExceptionMessage", out var text) ? text : failed.Reason;
        if (string.IsNullOrWhiteSpace(message))
        {
            return null;
        }

        return message.Length <= MaxErrorLength ? message : message[..MaxErrorLength];
    }
}
