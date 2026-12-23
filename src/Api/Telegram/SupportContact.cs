using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Telegram.Bots;

namespace Preppa.Api.Telegram;

/// <summary>
/// The support contact <c>/help</c> shows on both bots (SPEC "Buyruqlar": "Yordam va support kontakti"): the
/// <c>support_contact</c> setting (a JSON string, e.g. <c>"@preppa_support"</c>), or the platform bot. A cook's bot is the
/// one place where the platform bot's name may still be asked inside the webhook's transaction, for 5 seconds at most: when
/// Telegram did not tell it at the start. Asking before it would stop every cook's bot together with the platform's.
/// </summary>
public sealed class SupportContact(PreppaDbContext db, PlatformBot platform)
{
    public const string SettingKey = "support_contact";

    public async Task<string> GetAsync(CancellationToken cancellationToken)
    {
        var value = await db.Settings
            .Where(setting => setting.Key == SettingKey)
            .Select(setting => setting.Value)
            .SingleOrDefaultAsync(cancellationToken);
        if (value is not null)
        {
            try
            {
                if (JsonSerializer.Deserialize<string>(value) is { Length: > 0 } contact)
                {
                    return contact;
                }
            }
            catch (JsonException)
            {
                // Not a JSON string: fall back to the platform bot.
            }
        }

        return "@" + await platform.GetUsernameAsync(cancellationToken);
    }
}
