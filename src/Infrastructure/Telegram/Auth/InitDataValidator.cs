using System.Text.Json;

namespace Oshpazim.Infrastructure.Telegram.Auth;

public static class InitDataValidator
{
    public static TelegramAuthResult<TelegramWebAppUser> Validate(
        string initData, string botToken, DateTimeOffset now, TimeSpan maxAge)
    {
        var fields = WebAppSignature.Parse(initData);
        if (fields is null)
        {
            return TelegramAuthResult<TelegramWebAppUser>.Fail(TelegramAuthFailure.Malformed);
        }

        var failure = WebAppSignature.Verify(fields, WebAppSignature.WebAppSecret(botToken))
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
