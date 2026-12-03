using System.Globalization;

namespace Oshpazim.Infrastructure.Telegram.Auth;

/// <summary>Legacy Telegram Login Widget check (<c>secret = SHA256(platform bot token)</c>).</summary>
public static class LoginWidgetValidator
{
    public static TelegramAuthResult<TelegramLoginUser> Validate(
        IReadOnlyDictionary<string, string> fields, string platformBotToken, DateTimeOffset now, TimeSpan maxAge)
    {
        var failure = WebAppSignature.Verify(fields, WebAppSignature.LoginWidgetSecret(platformBotToken))
            ?? WebAppSignature.CheckAuthDate(fields, now, maxAge);
        if (failure is not null)
        {
            return TelegramAuthResult<TelegramLoginUser>.Fail(failure.Value);
        }

        if (!fields.TryGetValue("id", out var rawId)
            || !long.TryParse(rawId, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            || !fields.TryGetValue("first_name", out var firstName)
            || string.IsNullOrEmpty(firstName))
        {
            return TelegramAuthResult<TelegramLoginUser>.Fail(TelegramAuthFailure.Malformed);
        }

        fields.TryGetValue("username", out var username);
        return TelegramAuthResult<TelegramLoginUser>.Ok(new TelegramLoginUser(id, firstName, username));
    }
}
