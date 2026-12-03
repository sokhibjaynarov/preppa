namespace Oshpazim.Domain.Cooks;

/// <summary>
/// Bot API limits on a bot's profile (<c>setMyName</c>, <c>setMyDescription</c>, <c>setMyShortDescription</c>).
/// Text is checked against them when it is entered, so setting the bot up never fails on length.
/// </summary>
public static class BotProfileLimits
{
    public const int Name = 64;

    public const int Description = 512;

    public const int ShortDescription = 120;
}
