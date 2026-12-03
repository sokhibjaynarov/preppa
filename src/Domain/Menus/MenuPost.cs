namespace Oshpazim.Domain.Menus;

/// <summary>
/// The menu's post in one Telegram group. A pending row is a publish target; once sent it holds the message.
/// </summary>
public sealed class MenuPost : ICookOwned
{
    public long Id { get; set; }

    public long CookId { get; set; }

    public long MenuId { get; set; }

    public long GroupId { get; set; }

    public MenuPostStatus Status { get; set; } = MenuPostStatus.Pending;

    /// <summary>Telegram message id; set exactly when the post is <see cref="MenuPostStatus.Posted"/>.</summary>
    public long? MessageId { get; set; }

    public DateTimeOffset? PostedAt { get; set; }

    /// <summary>The last sending error, for <see cref="MenuPostStatus.Failed"/>.</summary>
    public string? Error { get; set; }

    public DateTimeOffset? LastEditedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
