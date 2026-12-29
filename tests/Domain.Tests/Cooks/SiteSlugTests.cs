using Preppa.Domain.Cooks;

namespace Preppa.Domain.Tests.Cooks;

/// <summary>Cook site criterion 20: the name of a site, and the one suggested from the cook's.</summary>
public sealed class SiteSlugTests
{
    [Theory]
    [InlineData("aziza")]
    [InlineData("aziza-oshxonasi")]
    [InlineData("tort24")]
    [InlineData("abc")]
    [InlineData("a23456789012345678901234567890")]
    public void Valid(string slug) => Assert.True(SiteSlug.IsValid(slug));

    [Theory]
    [InlineData("")]
    [InlineData("ab")]
    [InlineData("a234567890123456789012345678901")]
    [InlineData("Aziza")]
    [InlineData("1aziza")]
    [InlineData("-aziza")]
    [InlineData("aziza-")]
    [InlineData("aziza--osh")]
    [InlineData("xn--80ak6aa92e")]
    [InlineData("aziza.osh")]
    [InlineData("aziza_osh")]
    [InlineData("азиза")]
    [InlineData("aziza\n")]
    [InlineData("a b")]
    public void Invalid(string slug) => Assert.False(SiteSlug.IsValid(slug));

    [Theory]
    [InlineData("admin", true)]
    [InlineData("api", true)]
    [InlineData("preppa", true)]
    [InlineData("preppa-support", true)]
    [InlineData("aziza", false)]
    [InlineData("admin-osh", false)]
    public void Reserved(string slug, bool reserved) => Assert.Equal(reserved, SiteSlug.IsReserved(slug));

    [Theory]
    [InlineData("Aziza oshxonasi", "aziza-oshxonasi")]
    [InlineData("Go'sht va guruch", "gosht-va-guruch")]
    [InlineData("Gʻunchaoy", "gunchaoy")]
    [InlineData("Азиза ошхонаси", "aziza-oshxonasi")]
    [InlineData("Қўзивой", "qozivoy")]
    [InlineData("Café Élite", "cafe-elite")]
    [InlineData("  \"Malika\" & qizlari!  ", "malika-qizlari")]
    [InlineData("24 soat osh", "soat-osh")]
    [InlineData("🍰", "oshxona")]
    [InlineData("Al", "oshxona-al")]
    [InlineData("Admin", "oshxona-admin")]
    [InlineData("Preppa Shop", "oshxona-preppa-shop")]
    [InlineData("Toshkent shahridagi eng mazali tortlar", "toshkent-shahridagi-eng-mazali")]
    public void Suggested_FromTheCooksName(string name, string slug)
    {
        Assert.Equal(slug, SiteSlug.Suggest(name));
        Assert.True(SiteSlug.IsValid(slug) && !SiteSlug.IsReserved(slug));
    }

    [Fact]
    public void Numbered_StaysValid()
    {
        Assert.Equal("aziza-2", SiteSlug.Numbered("aziza", 2));
        var longest = SiteSlug.Numbered("a2345678901234567890123456-890", 12);
        Assert.Equal("a2345678901234567890123456-12", longest);
        Assert.True(SiteSlug.IsValid(longest));
    }
}
