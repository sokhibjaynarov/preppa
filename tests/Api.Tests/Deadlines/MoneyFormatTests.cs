using Oshpazim.Api.Deadlines;
using Oshpazim.Domain.Users;

namespace Oshpazim.Api.Tests.Deadlines;

/// <summary>A bot text's amount: "72 000" in Uzbek and Russian, "72,000" in English (step 18, owner 2026-12-08).</summary>
public sealed class MoneyFormatTests
{
    [Theory]
    [InlineData(0, Language.Uz, "0")]
    [InlineData(950, Language.Uz, "950")]
    [InlineData(72_000, Language.Uz, "72 000")]
    [InlineData(72_000, Language.Ru, "72 000")]
    [InlineData(1_250_000, Language.Ru, "1 250 000")]
    [InlineData(72_000, Language.En, "72,000")]
    [InlineData(1_250_000, Language.En, "1,250,000")]
    [InlineData(950, Language.En, "950")]
    [InlineData(-5_000, Language.En, "-5,000")]
    public void Format_GroupsByLanguage(long amount, Language language, string expected) =>
        Assert.Equal(expected, DeadlineSummary.Format(amount, language));
}
