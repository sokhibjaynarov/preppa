using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Telegram.Bots;

namespace Oshpazim.Api.Telegram;

/// <summary>
/// The support contact <c>/help</c> shows on both bots (SPEC "Buyruqlar": "Yordam va support kontakti"): the
/// <c>support_contact</c> setting (a JSON string, e.g. <c>"@oshpazim_support"</c>), or the platform bot.
/// </summary>
public sealed class SupportContact(OshpazimDbContext db, PlatformBot platform)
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
