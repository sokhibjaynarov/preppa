using System.Globalization;
using System.Text.RegularExpressions;
using Preppa.Domain.Cooks;
using Preppa.Domain.Menus;
using Preppa.Infrastructure.Images;
using Preppa.Infrastructure.Persistence.Conventions;

namespace Preppa.Api.Tests;

/// <summary>
/// Every machine-readable <c>code</c> the API answers with must have a Mini App text in Uzbek, Russian and English
/// (<c>code_&lt;code&gt;</c> in web/miniapp/src/i18n/uz.ts, ru.ts and en.ts, step 18). A new code without its texts fails here, not
/// in front of a cook as a bare "Xatolik".
/// </summary>
public sealed partial class ErrorCodeTranslationsTests
{
    [Fact]
    public void EveryApiErrorCode_HasUzbekRussianAndEnglishText()
    {
        var root = RepositoryRoot();
        var codes = ApiCodes(root);
        Assert.Contains("sold_out", codes); // the scan works: a known code is found
        Assert.Contains("not_an_image", codes);

        foreach (var language in new[] { "uz", "ru", "en" })
        {
            var dictionary = File.ReadAllText(Path.Combine(root, "web", "miniapp", "src", "i18n", language + ".ts"));
            var missing = codes.Where(code => !Regex.IsMatch(dictionary, $@"^\s*code_{code}\s*:", RegexOptions.Multiline)).ToList();
            Assert.True(missing.Count == 0, $"{language}.ts has no text for: {string.Join(", ", missing)}");
        }
    }

    /// <summary>The way back: a text for a code that nothing answers any more is only downloaded, never shown.</summary>
    [Fact]
    public void EveryErrorText_IsForACodeTheServerKnows()
    {
        var root = RepositoryRoot();
        var known = ApiCodes(root);
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories))
        {
            known.UnionWith(QuotedWord().Matches(File.ReadAllText(file)).Select(match => match.Groups["word"].Value));
        }

        var dictionary = File.ReadAllText(Path.Combine(root, "web", "miniapp", "src", "i18n", "uz.ts"));
        var texts = Regex.Matches(dictionary, @"^\s*code_(?<code>\w+)\s*:", RegexOptions.Multiline).Select(match => match.Groups["code"].Value).ToList();
        Assert.Contains("sold_out", texts);
        Assert.Equal([], texts.Where(code => !known.Contains(code)));
    }

    /// <summary>A text that names a limit names the one the API enforces.</summary>
    [Theory]
    [InlineData("bonus_limit", BonusItem.MaxPerCook)]
    [InlineData("dish_limit", Dish.MaxActivePerCook)]
    [InlineData("set_limit", DishSet.MaxActivePerCook)]
    [InlineData("address_limit", Address.MaxActiveShared)]
    [InlineData("personal_address_limit", Address.MaxActivePersonal)]
    [InlineData("customer_address_limit", Address.MaxActivePersonal)]
    public void LimitTexts_NameTheEnforcedLimit(string code, int limit)
    {
        foreach (var language in new[] { "uz", "ru", "en" })
        {
            var dictionary = File.ReadAllText(Path.Combine(RepositoryRoot(), "web", "miniapp", "src", "i18n", language + ".ts"));
            var text = Regex.Match(dictionary, $@"^\s*code_{code}\s*:\s*(?<text>.+)$", RegexOptions.Multiline).Groups["text"].Value;
            Assert.Matches($@"\b{limit.ToString(CultureInfo.InvariantCulture)}\b", text);
        }
    }

    /// <summary>Codes written in the API source (problem helpers), plus the image rejection reasons.</summary>
    private static SortedSet<string> ApiCodes(string root)
    {
        var codes = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "src", "Api"), "*.cs", SearchOption.AllDirectories))
        {
            foreach (Match match in ProblemCode().Matches(File.ReadAllText(file)))
            {
                codes.Add(match.Groups["code"].Value);
            }
        }

        foreach (var reason in Enum.GetNames<ImageRejection>())
        {
            codes.Add(SnakeCaseEnum.ToSnakeCase(reason));
        }

        return codes;
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Preppa.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    /// <summary>
    /// <c>CookProblems.Conflict("code", …)</c>, <c>CookProblems.Problem(StatusCodes.X, "code", …)</c>,
    /// <c>Problem(StatusCodes.X, "code", …)</c> (CookPhotos).
    /// </summary>
    [GeneratedRegex(@"\b(?:Problem|BadRequest|Conflict|NotFound)\(\s*(?:StatusCodes\.\w+\s*,\s*)?""(?<code>[a-z][a-z_]*)""")]
    private static partial Regex ProblemCode();

    [GeneratedRegex(@"""(?<word>[a-z][a-z_]*)""")]
    private static partial Regex QuotedWord();
}
