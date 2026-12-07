using Oshpazim.Domain.Users;

namespace Oshpazim.Domain.Tests;

public sealed class TelegramLanguageCodeTests
{
    [Theory]
    [InlineData("ru", Language.Ru)]
    [InlineData("RU", Language.Ru)]
    [InlineData("ru-RU", Language.Ru)]
    [InlineData("uz", Language.Uz)]
    [InlineData("uz-Latn", Language.Uz)]
    [InlineData("en", Language.Uz)]
    [InlineData("rue", Language.Uz)]
    [InlineData("", Language.Uz)]
    [InlineData(null, Language.Uz)]
    public void ToLanguage_ReadsThePrimarySubtag(string? code, Language expected) =>
        Assert.Equal(expected, TelegramLanguageCode.ToLanguage(code));

    [Theory]
    [InlineData("uz", true)]
    [InlineData("UZ", true)]
    [InlineData("ru-RU", true)]
    [InlineData("en", false)]
    [InlineData("pt-br", false)]
    [InlineData("rue", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsSpoken_OnlyUzbekAndRussian(string? code, bool expected) =>
        Assert.Equal(expected, TelegramLanguageCode.IsSpoken(code));
}
