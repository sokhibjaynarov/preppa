using Oshpazim.Domain.Cooks;

namespace Oshpazim.Domain.Tests;

public sealed class BotProfileLimitsTests
{
    [Theory]
    [InlineData("bot.description", 512)]
    [InlineData("bot.short_description", 120)]
    [InlineData("cmd.start", 256)]
    [InlineData("cmd.today", 256)]
    [InlineData("bot.menu_button", 64)]
    public void ForTemplate_ProfileTexts_HaveTelegramLimit(string key, int expected) =>
        Assert.Equal(expected, BotProfileLimits.ForTemplate(key));

    [Theory]
    [InlineData("order.confirmed")]
    [InlineData("command.x")]
    public void ForTemplate_OtherKeys_NoLimit(string key) => Assert.Null(BotProfileLimits.ForTemplate(key));
}
