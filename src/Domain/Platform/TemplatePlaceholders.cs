using System.Text.RegularExpressions;

namespace Oshpazim.Domain.Platform;

/// <summary>
/// The <c>{name}</c> tokens of a message template. Code fills them in by name, so an edit may not add, drop or rename one;
/// a brace that is not part of a balanced <c>{word}</c> is plain text and no token.
/// </summary>
public static partial class TemplatePlaceholders
{
    public static IReadOnlySet<string> Of(string text) =>
        Token().Matches(text).Select(match => match.Groups[1].Value).ToHashSet(StringComparer.Ordinal);

    [GeneratedRegex(@"\{(\w+)\}", RegexOptions.CultureInvariant)]
    private static partial Regex Token();
}
