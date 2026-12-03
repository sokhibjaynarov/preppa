using System.Diagnostics.CodeAnalysis;

namespace Oshpazim.Domain.Users;

/// <summary>
/// Phone numbers in E.164 (<c>+998901234567</c>), the only form <c>users.phone</c> stores. Matching a person
/// across cooks compares these strings, so every number is normalized before it is stored or looked up.
/// </summary>
public static class PhoneNumber
{
    /// <summary>Digits of a local Uzbek number (<c>90 123 45 67</c>); the country code 998 is added.</summary>
    private const int UzbekLocalDigits = 9;

    private const string UzbekCountryCode = "998";

    private const int MinDigits = 8;

    /// <summary>E.164 allows at most 15 digits.</summary>
    private const int MaxDigits = 15;

    /// <summary>
    /// A number a person typed. Drops spaces, <c>-</c>, <c>(</c> and <c>)</c>, then a leading <c>+</c> or
    /// <c>00</c>. What remains must be ASCII digits. Nine digits with no <c>+</c> or <c>00</c> are a local Uzbek
    /// number and get 998 in front. The result has 8 to 15 digits and does not start with 0.
    /// </summary>
    public static bool TryNormalize(string? raw, [NotNullWhen(true)] out string? e164) =>
        TryNormalize(raw, uzbekLocalAllowed: true, out e164);

    /// <summary>
    /// A number that is always international, such as Telegram's contact <c>phone_number</c>. The same cleanup
    /// as <see cref="TryNormalize"/>, but 998 is never added: <c>298123456</c> is a Faroe Islands number.
    /// </summary>
    public static bool TryNormalizeInternational(string? raw, [NotNullWhen(true)] out string? e164) =>
        TryNormalize(raw, uzbekLocalAllowed: false, out e164);

    private static bool TryNormalize(string? raw, bool uzbekLocalAllowed, [NotNullWhen(true)] out string? e164)
    {
        e164 = null;
        if (raw is null)
        {
            return false;
        }

        var compact = string.Concat(raw.Where(c => !char.IsWhiteSpace(c) && c is not ('-' or '(' or ')')));
        var prefixLength = compact.StartsWith('+') ? 1
            : compact.StartsWith("00", StringComparison.Ordinal) ? 2
            : 0;
        var digits = compact[prefixLength..];

        if (digits.Length == 0 || !digits.All(char.IsAsciiDigit))
        {
            return false;
        }

        // An explicit + or 00 already says the number is international.
        if (uzbekLocalAllowed && prefixLength == 0 && digits.Length == UzbekLocalDigits)
        {
            digits = UzbekCountryCode + digits;
        }

        if (digits.Length is < MinDigits or > MaxDigits || digits[0] == '0')
        {
            return false;
        }

        e164 = "+" + digits;
        return true;
    }
}
