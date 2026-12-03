using Oshpazim.Domain.Users;

namespace Oshpazim.Domain.Tests;

public sealed class PhoneNumberTests
{
    [Theory]
    [InlineData("+998 90 123-45-67", "+998901234567")]
    [InlineData("998901234567", "+998901234567")]
    [InlineData("90 123 45 67", "+998901234567")]
    [InlineData("00998901234567", "+998901234567")]
    [InlineData("(90) 1234567", "+998901234567")]
    public void TryNormalize_ValidNumber_ReturnsE164(string raw, string expected)
    {
        Assert.True(PhoneNumber.TryNormalize(raw, out var e164));
        Assert.Equal(expected, e164);
    }

    [Theory]
    [InlineData("12")]
    [InlineData("abc")]
    [InlineData("+0901234567")]
    [InlineData("")]
    [InlineData(null)]
    public void TryNormalize_InvalidNumber_ReturnsFalse(string? raw)
    {
        Assert.False(PhoneNumber.TryNormalize(raw, out var e164));
        Assert.Null(e164);
    }
}
