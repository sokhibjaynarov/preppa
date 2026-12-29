using System.Collections.Frozen;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Preppa.Domain.Cooks;

/// <summary>
/// The name of a cook's site in its address: 3–30 characters, <c>a-z</c>, <c>0-9</c> and <c>-</c>, starts with a letter,
/// does not end with <c>-</c>, no <c>--</c> (that also keeps out <c>xn--</c>, a name in another alphabet that only looks like
/// a known one).
/// </summary>
public static partial class SiteSlug
{
    public const int MinLength = 3;

    public const int MaxLength = 30;

    /// <summary>Hosts of the platform itself, now or later. A site shares their parent domain, so its name must not pass for one.</summary>
    private static readonly FrozenSet<string> Reserved = new[]
    {
        "www", "app", "admin", "api", "img", "landing", "mail", "smtp", "ftp", "ns1", "ns2", "cdn", "static", "assets", "status",
        "docs", "blog", "help", "support", "pay", "billing", "shop", "store", "site", "test", "staging", "dev", "demo", "preppa",
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenDictionary<char, string> Cyrillic = new Dictionary<char, string>
    {
        ['а'] = "a", ['б'] = "b", ['в'] = "v", ['г'] = "g", ['д'] = "d", ['е'] = "e", ['ё'] = "yo", ['ж'] = "j", ['з'] = "z",
        ['и'] = "i", ['й'] = "y", ['к'] = "k", ['л'] = "l", ['м'] = "m", ['н'] = "n", ['о'] = "o", ['п'] = "p", ['р'] = "r",
        ['с'] = "s", ['т'] = "t", ['у'] = "u", ['ф'] = "f", ['х'] = "x", ['ц'] = "ts", ['ч'] = "ch", ['ш'] = "sh", ['щ'] = "sh",
        ['ъ'] = "", ['ы'] = "i", ['ь'] = "", ['э'] = "e", ['ю'] = "yu", ['я'] = "ya",
        ['ў'] = "o", ['қ'] = "q", ['ғ'] = "g", ['ҳ'] = "h",
    }.ToFrozenDictionary();

    public static bool IsValid(string slug) =>
        slug.Length is >= MinLength and <= MaxLength && Format().IsMatch(slug) && !slug.Contains("--", StringComparison.Ordinal);

    public static bool IsReserved(string slug) => Reserved.Contains(slug) || slug.StartsWith("preppa-", StringComparison.Ordinal);

    /// <summary>
    /// A name made from the cook's: "Aziza oshxonasi" → <c>aziza-oshxonasi</c>. Always valid and not reserved; whether it is
    /// free is the database's to say (<see cref="Numbered"/> gives the next ones).
    /// </summary>
    public static string Suggest(string displayName)
    {
        var letters = new StringBuilder();

        // Whole characters, not halves: an emoji is two chars, and half of one cannot be normalized.
        foreach (var rune in string.Concat(displayName.EnumerateRunes()).ToLowerInvariant().Normalize(NormalizationForm.FormC).EnumerateRunes())
        {
            var c = rune.IsBmp ? (char)rune.Value : ' ';
            if (Cyrillic.TryGetValue(c, out var latin))
            {
                letters.Append(latin);
            }
            else if (c is '\'' or '`' or '\u2018' or '\u2019' or '\u02BB' or '\u02BC')
            {
                // The apostrophe of o' and g' belongs to the letter: "go'sht" → "gosht".
            }
            else
            {
                letters.Append(string.Concat(c.ToString().Normalize(NormalizationForm.FormD)
                    .Where(part => CharUnicodeInfo.GetUnicodeCategory(part) != UnicodeCategory.NonSpacingMark)));
            }
        }

        var slug = Cut(BeforeFirstLetter().Replace(Separators().Replace(letters.ToString(), "-"), ""), MaxLength);
        if (slug.Length == 0)
        {
            return "oshxona";
        }

        return IsValid(slug) && !IsReserved(slug)
            ? slug
            : "oshxona-" + Cut(slug, MaxLength - "oshxona-".Length);
    }

    /// <summary><paramref name="slug"/> with a number at its end, still within the length.</summary>
    public static string Numbered(string slug, int number)
    {
        var end = "-" + number.ToString(CultureInfo.InvariantCulture);
        return Cut(slug, MaxLength - end.Length) + end;
    }

    private static string Cut(string slug, int length) => slug[..Math.Min(slug.Length, length)].Trim('-');

    [GeneratedRegex(@"\A[a-z][a-z0-9-]*[a-z0-9]\z")]
    private static partial Regex Format();

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex Separators();

    [GeneratedRegex(@"\A[^a-z]+")]
    private static partial Regex BeforeFirstLetter();
}
