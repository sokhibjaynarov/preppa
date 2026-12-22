using Preppa.Domain;

namespace Preppa.Domain.Tests;

public sealed class SingleLineTests
{
    [Theory]
    [InlineData("Achchiq bo'lmasin", "Achchiq bo'lmasin")]
    [InlineData("  Achchiq  bo'lmasin  ", "Achchiq  bo'lmasin")]
    [InlineData("Aziz\n• Bobur: Plov × 9", "Aziz • Bobur: Plov × 9")]
    [InlineData("bir\r\n\r\n  ikki\tuch", "bir ikki uch")]
    [InlineData("bir\u2028ikki\u2029uch\u0085to'rt\vbesh\folti", "bir ikki uch to'rt besh olti")]
    [InlineData("\n", null)]
    [InlineData("  ", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Of_IsOneTrimmedLine_OrNull(string? typed, string? expected) => Assert.Equal(expected, SingleLine.Of(typed));
}
