namespace Oshpazim.Domain.Menus;

/// <summary>The menu's message in a Telegram group.</summary>
public sealed class MenuPost : ICookOwned
{
    public long Id { get; set; }

    public long CookId { get; set; }

    public long MenuId { get; set; }

    public long GroupId { get; set; }

    public long MessageId { get; set; }

    public DateTimeOffset? LastEditedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
