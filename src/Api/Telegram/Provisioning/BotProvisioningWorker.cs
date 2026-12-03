using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Cooks;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Api.Telegram.Provisioning;

/// <summary>
/// Sets up every active bot with <c>profile_synced_at IS NULL</c>: at once when <see cref="ProvisioningSignal"/>
/// fires (a new bot, a new token), otherwise every <see cref="PollInterval"/>. A bot that fails waits longer before
/// each retry (up to <see cref="MaxBackoff"/>), so a broken bot does not flood <c>bot_errors</c>; a signal ends the
/// waits.
/// </summary>
public sealed class BotProvisioningWorker(
    IServiceScopeFactory scopes,
    ProvisioningSignal signal,
    TimeProvider time,
    ILogger<BotProvisioningWorker> logger) : BackgroundService
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(15);

    public static readonly TimeSpan MaxBackoff = TimeSpan.FromMinutes(10);

    private readonly Dictionary<long, (DateTimeOffset NextAttempt, TimeSpan Backoff)> _failures = [];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(exception, "Bot provisioning round failed.");
            }

            try
            {
                // A signal means a new bot or a new token: whatever failed before may work now.
                if (await signal.WaitAsync(PollInterval, time, stoppingToken))
                {
                    _failures.Clear();
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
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

        var now = time.GetUtcNow();
        foreach (var botId in pending)
        {
            if (_failures.TryGetValue(botId, out var failure) && failure.NextAttempt > now)
            {
                continue;
            }

            if (await ProvisionAsync(botId, cancellationToken))
            {
                _failures.Remove(botId);
                continue;
            }

            var backoff = failure.Backoff == TimeSpan.Zero
                ? PollInterval
                : TimeSpan.FromTicks(Math.Min(failure.Backoff.Ticks * 2, MaxBackoff.Ticks));
            _failures[botId] = (time.GetUtcNow() + backoff, backoff);
        }
    }

    /// <summary>
    /// One scope per bot, so one bot's failed save never leaks into the next bot's context; and one bot's unexpected
    /// failure (say, a token that no longer decrypts) never stops the others.
    /// </summary>
    private async Task<bool> ProvisionAsync(long botId, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<BotProvisioner>().ProvisionAsync(botId, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // The type only: an exception message is not guaranteed to be free of secrets.
            logger.LogError("Bot {BotId} set-up failed: {ExceptionType}.", botId, exception.GetType().Name);
            return false;
        }
    }
}
