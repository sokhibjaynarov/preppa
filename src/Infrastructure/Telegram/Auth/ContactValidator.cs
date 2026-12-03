using System.Text.Json;

namespace Oshpazim.Infrastructure.Telegram.Auth;

/// <summary>
/// Validates the raw <c>requestContact</c> response (<c>contact=...&amp;auth_date=...&amp;hash=...</c>).
/// The <c>auth_date</c> age is deliberately not checked: a previously shared contact may come back with an old date.
/// The caller must compare <c>UserId</c> with the session's Telegram id.
/// </summary>
public static class ContactValidator
{
    public static TelegramAuthResult<TelegramContact> Validate(string rawContact, string botToken)
    {
        var fields = WebAppSignature.Parse(rawContact);
        if (fields is null)
        {
            return TelegramAuthResult<TelegramContact>.Fail(TelegramAuthFailure.Malformed);
        }

        var failure = WebAppSignature.Verify(fields, WebAppSignature.WebAppSecret(botToken));
        if (failure is not null)
        {
            return TelegramAuthResult<TelegramContact>.Fail(failure.Value);
        }

        var contact = fields.TryGetValue("contact", out var json) ? ParseContact(json) : null;
        return contact is null
            ? TelegramAuthResult<TelegramContact>.Fail(TelegramAuthFailure.Malformed)
            : TelegramAuthResult<TelegramContact>.Ok(contact);
    }

    private static TelegramContact? ParseContact(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("user_id", out var userId)
                || userId.ValueKind != JsonValueKind.Number
                || !userId.TryGetInt64(out var userIdValue)
                || !root.TryGetProperty("phone_number", out var phone)
                || phone.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(phone.GetString()))
            {
                return null;
            }

            return new TelegramContact(userIdValue, phone.GetString()!);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
