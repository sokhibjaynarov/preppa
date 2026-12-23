using System.Text.RegularExpressions;

namespace Preppa.Domain;

/// <summary>
/// A text a person typed that stands in one line of a list (a name, a comment, an address field on the cook's packing
/// and delivery lists): a line break in it could pass for another customer's line, so it is stored without any.
/// </summary>
public static partial class SingleLine
{
    /// <summary>
    /// <paramref name="typed"/> trimmed, each run of line breaks (and other control characters) as one space; null when
    /// nothing is left.
    /// </summary>
    public static string? Of(string? typed) =>
        string.IsNullOrWhiteSpace(typed) ? null : Breaks().Replace(typed, " ").Trim() is { Length: > 0 } line ? line : null;

    [GeneratedRegex(@"\s*[\p{Cc}\p{Zl}\p{Zp}]+\s*")]
    private static partial Regex Breaks();
}
