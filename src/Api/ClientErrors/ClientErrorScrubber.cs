using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Preppa.Api.ClientErrors;

/// <summary>
/// The text of a browser's error as one line, without what a pattern can tell to be about a person or a session: page
/// addresses, queries, hashes, <c>initData</c>, tokens, phones, card numbers, e-mail addresses, user names, and whatever a
/// JSON parser quotes from an answer. What is left names the code that failed. The apps do the same before they send
/// (<c>web/*/src/errors/scrub.ts</c>), but the endpoint is anonymous: anyone can post anything, and the text goes to the
/// log, to Sentry and to the owners.
/// </summary>
public static class ClientErrorScrubber
{
    private const string Token = ":token";
    private const string Page = "page";

    /// <summary>Everything from a quote to the end of its line (<see cref="WithoutQuotedText"/>).</summary>
    private static readonly Regex Quoted = Pattern("""
        "[^\n]*
        """);

    /// <summary>An address with a scheme, or a domain with a path (Telegram makes a link of both).</summary>
    private static readonly Regex Address = Pattern("""(?:[A-Za-z][\w+.\-]*://|(?:[\w\-]+\.)+[A-Za-z]{2,}(?::\d+)?/)[^\s"'<>()]*""");

    private static readonly Regex Position = Pattern(@"(?::\d+){1,2}$");

    private static readonly Regex CourierPath = Pattern(@"/c/[\w\-]+");

    private static readonly Regex QueryOrHash = Pattern("""(/[^\s?#"'()]*)[?#][^\s"'()]+""");

    /// <summary><c>a=b&amp;c=d</c>, percent-encoded or base64 data: <c>initData</c> and launch parameters, in any piece of them.</summary>
    private static readonly Regex Encoded = Pattern(@"\S*(?:=\S*&|%[0-9A-Fa-f]{2}|;base64,)\S*");

    private static readonly Regex Assignment = Pattern("""([\w.\-\[\]]+)=[^\s&"'()<>,;=]+""");

    private static readonly Regex Jwt = Pattern(@"\beyJ[\w\-]+(?:\.[\w\-]+)*");

    private static readonly Regex BotToken = Pattern(@"\d{5,}:[\w\-]{20,}");

    private static readonly Regex LongWord = Pattern(@"[\w.\-]{24,}");

    private static readonly Regex LongRun = Pattern(@"[\w\-]{24,}");

    private static readonly Regex AtSign = Pattern(@"[\w.+\-]*@[\w.\-]{3,}");

    /// <summary>Seven digits or more, also with the separators of a phone or a card number.</summary>
    private static readonly Regex LongNumber = Pattern(@"\+?\d(?:[ ().\-]{0,2}\d){6,}");

    private static readonly Regex Script = Pattern(@"^[\w.\-]+\.(?:m?js|css|tsx?|json|html)$");

    public static string Clean(string text, int maxLength)
    {
        var clean = Readable(WholeWords(text, maxLength * 2));
        clean = Quoted.Replace(clean, WithoutQuotedText);
        clean = Address.Replace(clean, FileOrPage);
        clean = CourierPath.Replace(clean, "/c/" + Token);
        clean = QueryOrHash.Replace(clean, "$1");
        clean = Encoded.Replace(clean, ":data");
        clean = Assignment.Replace(clean, "$1=…");
        clean = Jwt.Replace(clean, Token);
        clean = BotToken.Replace(clean, Token);
        clean = LongWord.Replace(clean, WithoutRandomRuns);
        clean = AtSign.Replace(clean, WithoutPerson);
        clean = LongNumber.Replace(clean, "#");

        var line = string.Join(" | ", clean.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
        return line.Length <= maxLength ? line : line[..(char.IsHighSurrogate(line[maxLength - 1]) ? maxLength - 1 : maxLength)];
    }

    /// <summary>Not backtracking: linear in the text, whatever somebody posts.</summary>
    private static Regex Pattern([StringSyntax(StringSyntaxAttribute.Regex)] string pattern) =>
        new(pattern, RegexOptions.NonBacktracking | RegexOptions.CultureInvariant);

    /// <summary>The start of a long text without a piece of a word at its end: the rest of a cut token looks like any word.</summary>
    private static string WholeWords(string text, int maxLength)
    {
        if (text.Length <= maxLength)
        {
            return text;
        }

        var end = maxLength;
        while (end > 0 && !char.IsWhiteSpace(text[end]))
        {
            end--;
        }

        return text[..end];
    }

    /// <summary>
    /// Every line break is "\n" and every other gap one space; control characters (a terminal's escape codes) and invisible
    /// ones (marks that turn the direction of the text) are gone.
    /// </summary>
    private static string Readable(string text)
    {
        var readable = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value is '\n' or '\r' or '\u0085' or '\u2028' or '\u2029')
            {
                readable.Append('\n');
            }
            else if (Rune.IsWhiteSpace(rune))
            {
                if (readable is not [.., ' '])
                {
                    readable.Append(' ');
                }
            }
            else if (rune != Rune.ReplacementChar && Rune.GetUnicodeCategory(rune) is not (UnicodeCategory.Control or UnicodeCategory.Format))
            {
                readable.Append(rune.ToString());
            }
        }

        return readable.ToString();
    }

    /// <summary>From the first to the last quote of the line: a parser cuts its quote anywhere, so pairs cannot be trusted.</summary>
    private static string WithoutQuotedText(Match match) =>
        match.Value.Count(character => character == '"') % 2 == 0
            ? "\"…\"" + match.Value[(match.Value.LastIndexOf('"') + 1)..]
            : "\"…\"";

    /// <summary>A script's address becomes its file name with the line and column, the courier's page its pattern, any other "page".</summary>
    private static string FileOrPage(Match match)
    {
        if (IsScript(match.Value[..match.Value.IndexOf('/')]))
        {
            return match.Value; // a package ("@tma.js/bridge"), not a domain
        }

        var address = match.Value.TrimEnd('.', ',', ';', ':', '!', '?');
        var position = Position.Match(address).Value;
        var path = address.Split('?', '#')[0];
        path = path.EndsWith(position, StringComparison.Ordinal) ? path[..^position.Length] : path;
        var file = path[(path.LastIndexOf('/') + 1)..];
        var kept = IsScript(file) ? file + position
            : path.Contains("/c/", StringComparison.Ordinal) ? "/c/" + Token + position
            : Page;
        return kept + match.Value[address.Length..]; // the sentence goes on
    }

    /// <summary>A long random string is a token or a key; the hashed file name of a script is not.</summary>
    private static string WithoutRandomRuns(Match match) =>
        IsScript(match.Value)
            ? match.Value
            : LongRun.Replace(match.Value, run => run.Length >= 32 || run.Value.Any(char.IsDigit) ? Token : run.Value);

    /// <summary>An e-mail address or a user name, but not a frame of Safari's stack ("render@index-x.js:1:2").</summary>
    private static string WithoutPerson(Match match)
    {
        var at = match.Value.IndexOf('@');
        var place = match.Value[(at + 1)..];
        return place == Page || IsScript(place) ? match.Value : at == 0 ? "@…" : "[email]";
    }

    private static bool IsScript(string name) => Script.IsMatch(name);
}
