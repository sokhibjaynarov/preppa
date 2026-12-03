using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Cooks;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Api.Telegram.Provisioning;

/// <summary>
/// The set-up state of cook bots (<c>cook_bot_setup_steps</c>) and the per-bot lock. Every operation on one bot (the
/// set-up worker, a token refresh, a profile change) takes <see cref="LockAsync"/> first, inside its transaction, so
/// they run one at a time and none overwrites another's outcome.
/// </summary>
public sealed class BotSetup(OshpazimDbContext db, TimeProvider time)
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

    /// <summary>
    /// (Re)opens <paramref name="kinds"/> to be applied now, and brings every other open step forward too: a new token
    /// or a changed profile may be what it was waiting for. The bot is no longer synced until all are done.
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
