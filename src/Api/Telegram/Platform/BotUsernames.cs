using System.Text;

namespace Oshpazim.Api.Telegram.Platform;

/// <summary>
/// The username suggested in a cook's "create my bot" link: a Latin slug of the cook's name, a random part (so two
/// cooks never get the same suggestion and nobody can guess it from a cook id) and <c>_bot</c>. Telegram usernames:
/// 5–32 characters of <c>a-z 0-9 _</c>, starting with a letter and ending with <c>bot</c>. The username proves
/// nothing: linking a bot rests on <c>bot_creation_requests</c>.
/// </summary>
public static class BotUsernames
{
    private const int MaxLength = 32;
    private const int RandomLength = 6;
    private const string Fallback = "oshpaz";
    private const string RandomAlphabet = "abcdefghijklmnopqrstuvwxyz0123456789";

    private static readonly Dictionary<char, string> Cyrillic = new()
    {
        ['а'] = "a", ['б'] = "b", ['в'] = "v", ['г'] = "g", ['д'] = "d", ['е'] = "e", ['ё'] = "yo", ['ж'] = "j",
        ['з'] = "z", ['и'] = "i", ['й'] = "y", ['к'] = "k", ['л'] = "l", ['м'] = "m", ['н'] = "n", ['о'] = "o",
        ['п'] = "p", ['р'] = "r", ['с'] = "s", ['т'] = "t", ['у'] = "u", ['ф'] = "f", ['х'] = "x", ['ц'] = "ts",
        ['ч'] = "ch", ['ш'] = "sh", ['щ'] = "sh", ['ъ'] = "", ['ы'] = "i", ['ь'] = "", ['э'] = "e", ['ю'] = "yu",
        ['я'] = "ya", ['ў'] = "o", ['қ'] = "q", ['ғ'] = "g", ['ҳ'] = "h",
    };

    public static string Suggest(string displayName)
    {
        var suffix = "_" + System.Security.Cryptography.RandomNumberGenerator.GetString(RandomAlphabet, RandomLength) + "_bot";
        var slug = Slug(displayName);
        if (slug.Length == 0 || !char.IsAsciiLetter(slug[0]))
        {
            slug = Fallback;
        }

        var room = MaxLength - suffix.Length;
        if (slug.Length > room)
        {
            slug = slug[..room].TrimEnd('_');
        }

        return slug + suffix;
    }

    /// <summary>The <c>t.me/newbot</c> link that opens Telegram's managed bot creation with name and username filled in.</summary>
    public static string NewBotLink(string platformBotUsername, string suggestedUsername, string name) =>
        $"https://t.me/newbot/{platformBotUsername}/{suggestedUsername}?name={Uri.EscapeDataString(name)}";

    private static string Slug(string name)
    {
        var builder = new StringBuilder(name.Length);
        foreach (var character in name.ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(character))
            {
                builder.Append(character);
            }
            else if (Cyrillic.TryGetValue(character, out var latin))
            {
                builder.Append(latin);
            }
            else if (character is '\'' or 'ʻ' or 'ʼ' or '‘' or '’' or '`')
            {
                // o'zbek apostrophes: "Sho'ira" → "shoira".
            }
            else if (builder.Length > 0 && builder[^1] != '_')
            {
                builder.Append('_');
            }
        }

        return builder.ToString().Trim('_');
    }
}
