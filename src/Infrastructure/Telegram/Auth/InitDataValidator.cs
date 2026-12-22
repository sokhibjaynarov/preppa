using System.Text.Json;

namespace Preppa.Infrastructure.Telegram.Auth;

/// <summary>
/// Mini App <c>initData</c> is signed twice, and both must be right: the <c>hash</c> with the token of the bot whose Mini App
/// sent it, and the <c>signature</c> with Telegram's own key for that bot.
/// </summary>
public static class InitDataValidator
{
    /// <param name="telegramPublicKey"><c>Telegram:InitDataPublicKey</c>, 32 bytes.</param>
    public static TelegramAuthResult<TelegramWebAppUser> Validate(
        string initData, long botId, string botToken, byte[] telegramPublicKey, DateTimeOffset now, TimeSpan maxAge)
    {
        var fields = WebAppSignature.Parse(initData);
        if (fields is null)
        {
            return TelegramAuthResult<TelegramWebAppUser>.Fail(TelegramAuthFailure.Malformed);
        }

        var failure = WebAppSignature.Verify(fields, WebAppSignature.WebAppSecret(botToken))
            ?? InitDataSignature.Verify(fields, botId, telegramPublicKey)
            ?? WebAppSignature.CheckAuthDate(fields, now, maxAge);
        if (failure is not null)
        {
            return TelegramAuthResult<TelegramWebAppUser>.Fail(failure.Value);
        }

        if (!fields.TryGetValue("user", out var userJson))
        {
            return TelegramAuthResult<TelegramWebAppUser>.Fail(TelegramAuthFailure.MissingUser);
        }

        var user = ParseUser(userJson);
        return user is null
            ? TelegramAuthResult<TelegramWebAppUser>.Fail(TelegramAuthFailure.Malformed)
            : TelegramAuthResult<TelegramWebAppUser>.Ok(user);
    }

    private static TelegramWebAppUser? ParseUser(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("id", out var id)
                || id.ValueKind != JsonValueKind.Number
                || !id.TryGetInt64(out var idValue)
                || OptionalString(root, "first_name") is not { } firstName)
            {
                return null;
            }

            return new TelegramWebAppUser(
                idValue,
                firstName,
                OptionalString(root, "last_name"),
                OptionalString(root, "username"),
                OptionalString(root, "language_code"));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? OptionalString(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
