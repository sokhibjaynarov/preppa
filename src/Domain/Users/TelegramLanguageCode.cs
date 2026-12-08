namespace Oshpazim.Domain.Users;

/// <summary>
/// Telegram's <c>language_code</c> (an IETF tag such as <c>ru</c>, <c>ru-RU</c>, <c>uz</c>): only its primary subtag
/// counts, case ignored. One rule for the new <c>users</c> row, the language of someone without one, and whether the
/// platform bot asks the language first.
/// </summary>
public static class TelegramLanguageCode
{
    /// <summary>Russian for <c>ru</c> (any region), Uzbek for everything else.</summary>
    public static Language ToLanguage(string? code) => Is(code, "ru") ? Language.Ru : Language.Uz;

    /// <summary>
    /// A language the bots pick on their own: <c>uz</c> or <c>ru</c>, with or without a region. English (<c>en</c>) is not one:
    /// it is spoken only when picked (owner, 2026-12-08), so an <c>en</c> user is asked first like any other.
    /// </summary>
    public static bool IsSpoken(string? code) => Is(code, "uz") || Is(code, "ru");

    private static bool Is(string? code, string primary)
    {
        if (string.IsNullOrEmpty(code))
        {
            return false;
        }

        var dash = code.IndexOf('-', StringComparison.Ordinal);
        return (dash < 0 ? code : code[..dash]).Equals(primary, StringComparison.OrdinalIgnoreCase);
    }
}
