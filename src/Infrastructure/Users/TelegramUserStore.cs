using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Telegram.Auth;

namespace Oshpazim.Infrastructure.Users;

/// <summary>Creates or refreshes the <c>users</c> row of a Telegram user who signed in. Platform code: no tenant.</summary>
public sealed class TelegramUserStore(OshpazimDbContext db)
{
    /// <summary>
    /// One atomic statement, so parallel first logins create one row. A new row takes the Telegram language
    /// (<c>ru</c>, any region, or else <c>uz</c>); an existing row keeps <c>first_name</c> and <c>language</c>, which the
    /// user may have edited in the profile, and only <c>username</c> follows Telegram.
    /// </summary>
    /// <returns>The user's id.</returns>
    public async Task<long> UpsertAsync(TelegramWebAppUser user, CancellationToken cancellationToken)
    {
        var isRussian = TelegramLanguageCode.ToLanguage(user.LanguageCode) == Language.Ru;

        // users has no cook_id (it is not a cook-owned table), so there is no tenant clause to add.
        // ToListAsync, not SingleAsync: a DML statement cannot be composed over.
        var ids = await db.Database.SqlQuery<long>($"""
            INSERT INTO users (telegram_user_id, first_name, username, language)
            VALUES ({user.Id}, {user.FirstName}, {user.Username},
                    CASE WHEN {isRussian} THEN 'ru' ELSE 'uz' END)
            ON CONFLICT (telegram_user_id) DO UPDATE SET username = EXCLUDED.username
            RETURNING id AS "Value"
            """).ToListAsync(cancellationToken);
        return ids.Single();
    }

    /// <summary>
    /// The language the user picked in a bot (<c>/language</c>): one atomic statement that creates the row of someone
    /// the platform has not seen yet (with that language) or changes the existing row's <c>language</c>. Every bot text
    /// and the Mini App read this one column.
    /// </summary>
    /// <returns>The user's id.</returns>
    public async Task<long> SetLanguageAsync(TelegramWebAppUser user, Language language, CancellationToken cancellationToken)
    {
        var code = language switch { Language.Ru => "ru", Language.En => "en", _ => "uz" };
        var ids = await db.Database.SqlQuery<long>($"""
            INSERT INTO users (telegram_user_id, first_name, username, language)
            VALUES ({user.Id}, {user.FirstName}, {user.Username}, {code})
            ON CONFLICT (telegram_user_id) DO UPDATE SET username = EXCLUDED.username, language = EXCLUDED.language
            RETURNING id AS "Value"
            """).ToListAsync(cancellationToken);
        return ids.Single();
    }
}
