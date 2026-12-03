using Oshpazim.Domain.Users;

namespace Oshpazim.Domain.Cooks;

/// <summary>A Telegram group linked to one of the cook's bots.</summary>
public sealed class TgGroup : ICookOwned
{
    public long Id { get; set; }

    public long CookId { get; set; }

    public long CookBotId { get; set; }

    public long ChatId { get; set; }

    public required string Title { get; set; }

    public int? MemberCount { get; set; }

    public GroupBotStatus BotStatus { get; set; }

    public DateTimeOffset? BotRemovedAt { get; set; }

    public DateTimeOffset LinkedAt { get; set; }

    /// <summary>Language of this group's menu posts; set to the cook's language when the group is linked.</summary>
    public Language Language { get; set; } = Language.Uz;

    public DateTimeOffset CreatedAt { get; set; }
}
