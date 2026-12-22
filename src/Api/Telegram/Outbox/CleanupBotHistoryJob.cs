using Hangfire;
using Microsoft.EntityFrameworkCore;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Api.Telegram.Outbox;

/// <summary>
/// CleanupBotHistory (SPEC "Background job'lar"), daily 04:15 Tashkent: deletes what the bots' tables no longer need. A
/// finished message holds names, phones and addresses in plain text (30 days, then gone); one with an
/// <see cref="Domain.Platform.OutboxMessage.AlertKey"/> stays, because it is what keeps an event from being told twice and a
/// broadcast's numbers. Bot API errors are kept 90 days, received update ids 7. In batches, so no long lock and no huge
/// transaction. Platform code across cooks: EF with the filter ignored, no raw SQL.
/// </summary>
public sealed class CleanupBotHistoryJob(PreppaDbContext db, TimeProvider time, ILogger<CleanupBotHistoryJob> logger)
{
    public const string Id = "cleanup-bot-history";

    /// <summary>04:15 Asia/Tashkent (+05:00) is 23:15 UTC.</summary>
    public const string Cron = "15 23 * * *";

    public const int BatchSize = 5_000;

    private static readonly TimeSpan MessagesKept = TimeSpan.FromDays(30);

    private static readonly TimeSpan ErrorsKept = TimeSpan.FromDays(90);

    private static readonly TimeSpan UpdatesKept = TimeSpan.FromDays(7);

    [AutomaticRetry(Attempts = 3)]
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var messagesBefore = now - MessagesKept;
        var errorsBefore = now - ErrorsKept;
        var updatesBefore = now - UpdatesKept;
        var messages = await DeleteAsync(
            db.OutboxMessages
                .Where(message => message.CreatedAt < messagesBefore && message.AlertKey == null && (message.SentAt != null || message.FailedAt != null))
                .OrderBy(message => message.Id),
            cancellationToken);
        var errors = await DeleteAsync(
            db.BotErrors.IgnoreQueryFilters([TenantFilter.Name]).Where(error => error.CreatedAt < errorsBefore).OrderBy(error => error.Id),
            cancellationToken);
        var updates = await DeleteAsync(
            db.ReceivedUpdates.Where(update => update.CreatedAt < updatesBefore).OrderBy(update => update.BotId).ThenBy(update => update.UpdateId),
            cancellationToken);
        logger.LogInformation(
            "Bot history cleaned up: {Messages} messages, {Errors} errors and {Updates} update ids deleted.", messages, errors, updates);
    }

    private static async Task<int> DeleteAsync<T>(IOrderedQueryable<T> old, CancellationToken cancellationToken)
    {
        var total = 0;
        int deleted;
        do
        {
            deleted = await old.Take(BatchSize).ExecuteDeleteAsync(cancellationToken);
            total += deleted;
        }
        while (deleted == BatchSize);

        return total;
    }
}
