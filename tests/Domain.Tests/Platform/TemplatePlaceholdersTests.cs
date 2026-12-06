using Oshpazim.Domain.Platform;

namespace Oshpazim.Domain.Tests.Platform;

/// <summary>Step 14, Task 12: a template edit may not change the <c>{name}</c> tokens the code fills in.</summary>
public sealed class TemplatePlaceholdersTests
{
    [Fact]
    public void Of_ReturnsEveryNamedToken()
    {
        Assert.Equal(["name", "total"], TemplatePlaceholders.Of("Salom {name}, {total} so'm").Order());
    }

    [Fact]
    public void Of_CountsARepeatedTokenOnce()
    {
        Assert.Equal(["name"], TemplatePlaceholders.Of("{name}, {name}!"));
    }

    [Theory]
    [InlineData("Salom {name")]
    [InlineData("Salom name}")]
    [InlineData("Salom {} {  }")]
    [InlineData("Salom")]
    [InlineData("")]
    public void Of_IgnoresUnbalancedAndEmptyBraces(string text)
    {
        Assert.Empty(TemplatePlaceholders.Of(text));
    }

    [Fact]
    public void Of_KeepsTheBalancedTokenNextToAnUnbalancedBrace()
    {
        Assert.Equal(["a"], TemplatePlaceholders.Of("{a} {b"));
    }
}
