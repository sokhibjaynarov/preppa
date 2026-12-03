namespace Oshpazim.Domain.Cooks;

/// <summary>The cook bot's membership status in a Telegram group (from <c>my_chat_member</c>).</summary>
public enum GroupBotStatus
{
    Member,
    Administrator,
    Restricted,
    Left,
    Kicked,
}
