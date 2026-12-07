using System.Text.Json;
using System.Text.Json.Nodes;

namespace Oshpazim.Domain.Cooks;

/// <summary>
/// The cook's one card for transfers (SPEC "Karta cheki", step 16): <c>cooks.payment_details</c> =
/// <c>{"card_number", "card_holder", "card_bank"}</c>. The number is 16 digits without spaces; holder and bank are kept only
/// with a number.
/// </summary>
public sealed record PaymentCard(string Number, string? Holder, string? Bank)
{
    public const int MaxHolder = 100;

    public const int MaxBank = 32;

    /// <summary>The card in <paramref name="paymentDetails"/>, or null (no details, no number, or not JSON).</summary>
    public static PaymentCard? Parse(string? paymentDetails)
    {
        if (string.IsNullOrWhiteSpace(paymentDetails))
        {
            return null;
        }

        try
        {
            using var json = JsonDocument.Parse(paymentDetails);
            var number = Text(json.RootElement, "card_number");
            return number is null ? null : new PaymentCard(number, Text(json.RootElement, "card_holder"), Text(json.RootElement, "card_bank"));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public string ToJson() => new JsonObject
    {
        ["card_number"] = Number,
        ["card_holder"] = Holder,
        ["card_bank"] = Bank,
    }.ToJsonString();

    /// <summary>The last four digits ("•••• 1234" on the receipt screens).</summary>
    public string Last4 => Number.Length >= 4 ? Number[^4..] : Number;

    /// <summary>Digits only: spaces dropped; null when the result is not 16 ASCII digits.</summary>
    public static string? Normalize(string? input)
    {
        if (input is null)
        {
            return null;
        }

        var digits = new string(input.Where(c => c != ' ').ToArray());
        return digits.Length == 16 && digits.All(char.IsAsciiDigit) ? digits : null;
    }

    /// <summary>The Luhn check every real card number passes (catches a mistyped digit or two swapped neighbours).</summary>
    public static bool PassesLuhn(string digits)
    {
        var sum = 0;
        for (var i = 0; i < digits.Length; i++)
        {
            var digit = digits[digits.Length - 1 - i] - '0';
            if (i % 2 == 1)
            {
                digit *= 2;
                if (digit > 9)
                {
                    digit -= 9;
                }
            }

            sum += digit;
        }

        return digits.Length > 0 && sum % 10 == 0;
    }

    private static string? Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()!.Trim()
            : null;
}
