using Microsoft.EntityFrameworkCore;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using TelegramUser = Telegram.Bot.Types.User;

namespace Preppa.Api.Telegram.Platform;

/// <summary>The person an update of the platform bot comes from, as <c>users</c> knows them.</summary>
internal static class PlatformUsers
{
    /// <summary>Someone with a <c>users</c> row: their language is saved (picked, or taken from Telegram on first contact).</summary>
    public static Task<bool> KnownAsync(PreppaDbContext db, TelegramUser from, CancellationToken cancellationToken) =>
        db.Users.IgnoreQueryFilters([TenantFilter.Name]).AnyAsync(user => user.TelegramUserId == from.Id, cancellationToken);

    /// <summary>The user's saved language, or Telegram's for someone not in <c>users</c> yet.</summary>
    public static async Task<Language> LanguageAsync(PreppaDbContext db, TelegramUser from, CancellationToken cancellationToken) =>
        await db.Users.IgnoreQueryFilters([TenantFilter.Name])
            .Where(user => user.TelegramUserId == from.Id)
            .Select(user => (Language?)user.Language)
            .SingleOrDefaultAsync(cancellationToken)
        ?? BotTexts.LanguageOf(from.LanguageCode);
}
