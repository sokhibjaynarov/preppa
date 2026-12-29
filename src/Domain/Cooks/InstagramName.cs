using System.Text.RegularExpressions;

namespace Preppa.Domain.Cooks;

/// <summary>An Instagram username, from what people paste: <c>@name</c>, a profile link or the name itself.</summary>
public static partial class InstagramName
{
    public const int MaxLength = 30;

    /// <summary>The username in lower case; null when the text is none.</summary>
    public static string? Normalize(string typed)
    {
        var match = Typed().Match(typed.Trim());
        return match.Success ? match.Groups["name"].Value.ToLowerInvariant() : null;
    }

    public static string Url(string name) => $"https://www.instagram.com/{name}/";

    [GeneratedRegex(@"\A(?:@|(?:https?://)?(?:www\.)?instagram\.com/)?(?<name>[a-z0-9._]{1,30})/?(?:\?[^\s]*)?\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Typed();
}
