using Microsoft.EntityFrameworkCore;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Api.Telegram;

/// <summary>
/// <c>cook_customers.can_message</c>: whether a cook's bot may write to a customer in private. Set when the customer
/// writes to the bot or grants <c>requestWriteAccess</c>; cleared when Telegram refuses a private message (403: the
/// customer blocked the bot). Platform code (webhook, outbox sender): no tenant, so it names the cook itself.
/// </summary>
public static class CustomerMessaging
{
    /// <summary>Updates the customer's profile at the cook, if they have one; a person with no profile is left alone.</summary>
    public static async Task<int> SetAsync(
        OshpazimDbContext db, long cookId, long telegramUserId, bool canMessage, CancellationToken cancellationToken)
    {
        var userId = await db.Users
            .IgnoreQueryFilters([TenantFilter.Name])
            .Where(user => user.TelegramUserId == telegramUserId)
            .Select(user => (long?)user.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (userId is null)
        {
            return 0;
        }

        return await db.CookCustomers
            .IgnoreQueryFilters([TenantFilter.Name])
            .Where(profile => profile.CookId == cookId && profile.UserId == userId && profile.CanMessage != canMessage)
            .ExecuteUpdateAsync(setters => setters.SetProperty(profile => profile.CanMessage, canMessage), cancellationToken);
    }
}
