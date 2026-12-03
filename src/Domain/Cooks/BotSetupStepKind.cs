namespace Oshpazim.Domain.Cooks;

/// <summary>
/// One Bot API setting of a cook bot (SPEC "Oshpaz botini yaratish" step 5). Ordered: the webhook first, so the bot
/// receives updates even while a profile step keeps failing.
/// </summary>
public enum BotSetupStepKind
{
    Webhook,
    Name,
    Description,
    ShortDescription,
    Photo,
    Commands,
    MenuButton,

    /// <summary><c>setMySettings</c>: privacy mode on (the bot reads only commands addressed to it in groups).</summary>
    Settings,
}
