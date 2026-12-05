namespace Oshpazim.Api.Admin;

/// <summary>
/// Admin list and owner-bot <c>/cook</c> search: name always, phone only when the query is phone-shaped
/// (digits and separators). A lettered token must not also match phones on the digits extracted from it —
/// otherwise a search for "xz998klm" returns every cook whose number contains "998".
/// </summary>
public static class CookTextSearch
{
    public static bool Matches(string name, string? phone, string query, bool searchPhone)
    {
        if (name.Contains(query, StringComparison.CurrentCultureIgnoreCase))
        {
            return true;
        }

        if (!searchPhone)
        {
            return false;
        }

        var digits = new string(query.Where(char.IsAsciiDigit).ToArray());
        return digits.Length >= 3
            && query.All(IsPhoneChar)
            && phone is { } number
            && number.Contains(digits, StringComparison.Ordinal);
    }

    private static bool IsPhoneChar(char c) =>
        char.IsAsciiDigit(c) || char.IsWhiteSpace(c) || c is '+' or '-' or '(' or ')' or '.';
}
