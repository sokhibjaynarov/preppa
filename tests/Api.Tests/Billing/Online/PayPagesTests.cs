using System.Text.RegularExpressions;
using Preppa.Api.Billing.Online;
using Preppa.Domain.Users;

namespace Preppa.Api.Tests.Billing.Online;

/// <summary>Step 19c: the /pay pages have a title and a text in every language, English without Cyrillic.</summary>
public sealed partial class PayPagesTests
{
    [Fact]
    public void EveryKind_HasTextInEveryLanguage_NoCyrillicInEnglish()
    {
        foreach (var kind in Enum.GetValues<PayPageKind>())
        {
            var uz = PayPageTexts.For(kind, Language.Uz);
            foreach (var language in Enum.GetValues<Language>())
            {
                var (title, text) = PayPageTexts.For(kind, language);
                Assert.False(string.IsNullOrWhiteSpace(title), $"{kind} {language}");
                Assert.False(string.IsNullOrWhiteSpace(text), $"{kind} {language}");

                var html = PayPages.Render(kind, language);
                Assert.Contains($"<html lang=\"{language.ToString().ToLowerInvariant()}\">", html, StringComparison.Ordinal);
                Assert.Contains(System.Net.WebUtility.HtmlEncode(title), html, StringComparison.Ordinal);
                Assert.Contains(System.Net.WebUtility.HtmlEncode(text), html, StringComparison.Ordinal);
                Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);

                if (language != Language.Uz)
                {
                    Assert.NotEqual(uz, (title, text));
                }

                if (language == Language.En)
                {
                    Assert.DoesNotMatch(Cyrillic(), title + text);
                }
            }
        }
    }

    [Fact]
    public void Texts_AreTheAgreedOnes()
    {
        Assert.Equal(("To'langan", "Bu hisob-faktura to'langan. Rahmat!"), PayPageTexts.For(PayPageKind.Paid, Language.Uz));
        Assert.Equal(
            ("Платёжный сервис не ответил", "Попробуйте чуть позже или оплатите картой."),
            PayPageTexts.For(PayPageKind.Unavailable, Language.Ru));
        Assert.Equal(("Too many attempts", "Try again in a minute."), PayPageTexts.For(PayPageKind.TooMany, Language.En));
    }

    [GeneratedRegex("\\p{IsCyrillic}")]
    private static partial Regex Cyrillic();
}
