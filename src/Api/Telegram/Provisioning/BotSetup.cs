using Microsoft.EntityFrameworkCore;
using Preppa.Domain.Cooks;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Api.Telegram.Provisioning;

/// <summary>
/// The set-up state of cook bots (<c>cook_bot_setup_steps</c>) and the per-bot lock. Every write on one bot (the
/// set-up worker, a token refresh, a profile change) takes <see cref="LockAsync"/> first, inside its transaction, and
/// only then reads the bot's row: a row read before the lock may be an older one, and a change made on it is lost.
/// So they run one at a time and none overwrites another's outcome. The lock is held for a moment only: nobody calls
/// Telegram under it.
/// </summary>
public sealed class BotSetup(PreppaDbContext db, TimeProvider time)
{
    public static readonly BotSetupStepKind[] AllSteps = Enum.GetValues<BotSetupStepKind>();

    /// <summary>A transaction-scoped PostgreSQL advisory lock on the bot id; released at commit or rollback.</summary>
    public async Task LockAsync(long botId, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("The bot lock needs a transaction: it is released when the transaction ends.");
        }

        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({botId})", cancellationToken);
    }

    /// <summary>The cook's bot, locked and read under its lock; null when the cook has none.</summary>
    public async Task<CookBot?> LockedBotAsync(long cookId, CancellationToken cancellationToken)
    {
        var bots = db.CookBots.IgnoreQueryFilters([TenantFilter.Name]).Where(bot => bot.CookId == cookId);
        while (await bots.Select(bot => (long?)bot.BotId).SingleOrDefaultAsync(cancellationToken) is { } botId)
        {
            await LockAsync(botId, cancellationToken);
            var bot = await bots.SingleOrDefaultAsync(cancellationToken);
            if (bot is null || bot.BotId == botId)
            {
                return bot;
            }

            // The cook got another bot between the two reads: that one is to be locked.
            db.Entry(bot).State = EntityState.Detached;
        }

        return null;
    }

    /// <summary>
    /// (Re)opens <paramref name="kinds"/> to be applied now, and brings every other open step forward too: a new token
    /// or a changed profile may be what it was waiting for. The bot is no longer synced until all are done. A step the
    /// set-up job is applying at this moment gets another <c>next_attempt_at</c> too, which is how the job sees that it
    /// has to be applied again.
    /// </summary>
    public async Task OpenAsync(CookBot bot, IEnumerable<BotSetupStepKind> kinds, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var steps = await db.CookBotSetupSteps
            .IgnoreQueryFilters([TenantFilter.Name])
            .Where(step => step.CookBotId == bot.Id)
            .ToListAsync(cancellationToken);

        foreach (var kind in kinds)
        {
            var step = steps.SingleOrDefault(existing => existing.Kind == kind);
            if (step is null)
            {
                step = new CookBotSetupStep { CookId = bot.CookId, CookBotId = bot.Id, Kind = kind, CreatedAt = now };
                db.CookBotSetupSteps.Add(step);
                steps.Add(step);
            }

            step.DoneAt = null;
            step.Attempts = 0;
            step.LastError = null;
        }

        foreach (var step in steps.Where(step => step.DoneAt is null))
        {
            step.NextAttemptAt = now;
        }

        bot.ProfileSyncedAt = null;
        await db.SaveChangesAsync(cancellationToken);
    }
}
