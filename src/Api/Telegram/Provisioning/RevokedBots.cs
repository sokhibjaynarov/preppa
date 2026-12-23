using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Telegram.Platform;
using Preppa.Domain.Cooks;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Telegram;
using Preppa.Infrastructure.Telegram.Bots;
using Telegram.Bot;

namespace Preppa.Api.Telegram.Provisioning;

/// <summary>
/// What a 401 on a cook bot's call leads to, wherever it came up (set-up, menu posts, the 5-minute check): the bot is
/// marked <c>token_revoked</c> and the owners are told, once, until a <c>managed_bot</c> update brings a new token
/// (SPEC "Oshpaz botini yaratish" step 7). One 401 alone is not enough: the refused token may be an old one, cached or on
/// its way when a new one was stored, so Telegram is asked again with exactly the token stored now.
/// </summary>
public sealed class RevokedBots(IServiceScopeFactory scopes, BotClients clients, BotGateway gateway, ILogger<RevokedBots> logger)
{
    /// <summary>Call it outside a transaction: it asks Telegram.</summary>
    /// <returns>True when the stored token is refused and the bot is now marked; false when the bot is fine, or not known to be dead.</returns>
    public async Task<bool> ConfirmAsync(BotTarget bot, CancellationToken cancellationToken)
    {
        if (bot.CookId is null)
        {
            // The platform bot's token is in the configuration: there is nothing to mark.
            return false;
        }

        // The next call reads the stored token again, whatever this one finds.
        clients.Invalidate(bot.BotId);
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<PreppaDbContext>();
        var stored = await db.CookBots.IgnoreQueryFilters([TenantFilter.Name])
            .Where(row => row.BotId == bot.BotId && row.Status == CookBotStatus.Active)
            .Select(row => row.TokenEncrypted)
            .SingleOrDefaultAsync(cancellationToken);
        if (stored is null || !await IsRefusedAsync(services.GetRequiredService<IBotTokenProtector>(), bot, stored, cancellationToken))
        {
            return false;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await services.GetRequiredService<BotSetup>().LockAsync(bot.BotId, cancellationToken);
        var found = await (
                from row in db.CookBots.IgnoreQueryFilters([TenantFilter.Name])
                join cook in db.Cooks.IgnoreQueryFilters([TenantFilter.Name]) on row.CookId equals cook.Id
                where row.BotId == bot.BotId
                select new { Bot = row, cook.DisplayName })
            .SingleOrDefaultAsync(cancellationToken);
        if (found is not { Bot.Status: CookBotStatus.Active } || !found.Bot.TokenEncrypted.AsSpan().SequenceEqual(stored))
        {
            // A new token was stored, or another call marked the bot, while Telegram answered.
            return false;
        }

        found.Bot.Status = CookBotStatus.TokenRevoked;
        await services.GetRequiredService<PlatformAlerts>().NotifyOwnersAsync(
            "owner.token_revoked", null, cancellationToken, ("cook", found.DisplayName), ("username", found.Bot.Username));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        services.GetRequiredService<AfterCommit>().Run();
        logger.LogWarning("Bot {BotId} of cook {CookId}: token rejected, bot marked token_revoked.", bot.BotId, bot.CookId);
        return true;
    }

    private async Task<bool> IsRefusedAsync(IBotTokenProtector protector, BotTarget bot, byte[] stored, CancellationToken cancellationToken)
    {
        try
        {
            var client = clients.Create(protector.Unprotect(bot.BotId, stored));
            await gateway.CallAsync(client, bot, null, "getMe", (given, ct) => given.GetMe(ct), cancellationToken);
            return false;
        }
        catch (BotCallFailedException exception)
        {
            return exception.IsUnauthorized;
        }
        catch (CryptographicException)
        {
            // Another key or a damaged row: Telegram was not asked, so nothing is known about the bot.
            return false;
        }
    }
}
