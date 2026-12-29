using Preppa.Domain.Cooks;

namespace Preppa.Domain.Tests.Cooks;

public sealed class InstagramNameTests
{
    [Theory]
    [InlineData("aziza.tort", "aziza.tort")]
    [InlineData(" @Aziza_Tort ", "aziza_tort")]
    [InlineData("https://www.instagram.com/aziza.tort/", "aziza.tort")]
    [InlineData("https://instagram.com/aziza?igsh=abc123==", "aziza")]
    [InlineData("instagram.com/aziza", "aziza")]
    public void Username_FromWhatPeoplePaste(string typed, string name) => Assert.Equal(name, InstagramName.Normalize(typed));

    [Theory]
    [InlineData("https://evil.example/aziza")]
    [InlineData("https://instagram.com.evil.example/aziza")]
    [InlineData("https://instagram.com/p/Cxyz/")]
    [InlineData("javascript:alert(1)")]
    [InlineData("aziza tort")]
    [InlineData("aziza\"onclick")]
    [InlineData("a234567890123456789012345678901")]
    [InlineData("@")]
    public void AnythingElse_IsNone(string typed) => Assert.Null(InstagramName.Normalize(typed));
}
