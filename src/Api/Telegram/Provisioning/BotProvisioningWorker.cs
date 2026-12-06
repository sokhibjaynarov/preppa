using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Cooks;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Api.Telegram.Provisioning;

/// <summary>
/// The set-up job: every <see cref="PollInterval"/>, and at once when <see cref="ProvisioningSignal"/> fires (a new
/// bot, a new token, a changed profile), it runs <see cref="BotProvisioner"/> for every active bot that is not synced.
/// Each step keeps its own retry time (<c>cook_bot_setup_steps.next_attempt_at</c>), so a failing step is retried
/// with a growing delay without holding up anything else.
/// </summary>
public sealed class BotProvisioningWorker(
    IServiceScopeFactory scopes,
    ProvisioningSignal signal,
    TimeProvider time,
    ILogger<BotProvisioningWorker> logger) : BackgroundService
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await ReconcileLinksAsync(stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError("Bot provisioning round failed: {ExceptionType}.", exception.GetType().Name);
            }

            try
            {
                await signal.WaitAsync(PollInterval, time, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>A changed public domain reopens every cook bot's link steps before the first round (<see cref="BotLinksReconciler"/>).</summary>
    private async Task ReconcileLinksAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<BotLinksReconciler>().ReconcileAsync(cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError("Bot link reconciliation failed: {ExceptionType}.", exception.GetType().Name);
        }
    }

    private async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        List<long> pending;
        await using (var scope = scopes.CreateAsyncScope())
        {
            pending = await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().CookBots
                .IgnoreQueryFilters([TenantFilter.Name])
                .Where(bot => bot.Status == CookBotStatus.Active && bot.ProfileSyncedAt == null)
                .OrderBy(bot => bot.Id)
                .Select(bot => bot.BotId)
                .ToListAsync(cancellationToken);
        }

        foreach (var botId in pending)
        {
            await ProvisionAsync(botId, cancellationToken);
        }
    }

    /// <summary>
    /// One scope per bot, so one bot's failed save never leaks into the next bot's context; and one bot's unexpected
    /// failure (a token that no longer decrypts, a concurrent change) never stops the others.
    /// </summary>
    private async Task ProvisionAsync(long botId, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<BotProvisioner>().ProvisionAsync(botId, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // The type only: an exception message is not guaranteed to be free of secrets.
            logger.LogError("Bot {BotId} set-up failed: {ExceptionType}.", botId, exception.GetType().Name);
        }
    }
}
