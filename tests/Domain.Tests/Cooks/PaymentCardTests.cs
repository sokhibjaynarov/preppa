using Oshpazim.Domain.Cooks;

namespace Oshpazim.Domain.Tests.Cooks;

public sealed class PaymentCardTests
{
    [Theory]
    [InlineData("8600000000000007", true)]
    [InlineData("8600123456789012", true)]
    [InlineData("8600000000000000", false)]
    [InlineData("8600123456789021", false)] // two neighbours swapped
    public void Luhn(string digits, bool valid) => Assert.Equal(valid, PaymentCard.PassesLuhn(digits));

    [Theory]
    [InlineData("8600 0000 0000 0007", "8600000000000007")]
    [InlineData("8600-0000-0000-0007", null)]
    [InlineData("8600 0000 0000 000", null)]
    [InlineData("860000000000000٧", null)] // a non-ASCII digit
    public void Normalize(string input, string? expected) => Assert.Equal(expected, PaymentCard.Normalize(input));

    [Fact]
    public void Json_RoundTrips_AndOldDetailsWithoutBankStillParse()
    {
        var card = new PaymentCard("8600000000000007", "Malika K", "Uzcard");
        Assert.Equal(card, PaymentCard.Parse(card.ToJson()));
        Assert.Equal(new PaymentCard("8600000000000007", "Ali", null), PaymentCard.Parse("""{"card_number":"8600000000000007","card_holder":"Ali"}"""));
        Assert.Null(PaymentCard.Parse("""{"card_holder":"Ali"}"""));
        Assert.Null(PaymentCard.Parse("not json"));
        Assert.Equal("0007", card.Last4);
    }
}
