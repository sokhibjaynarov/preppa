namespace Preppa.Domain.Menus;

/// <summary>
/// The menu's post in one Telegram group. A pending row is a publish target; once sent it holds the message.
/// </summary>
public sealed class MenuPost : ICookOwned
{
    /// <summary>The <see cref="MessageId"/> of a post whose id was lost with Telegram's answer: no message has it.</summary>
    public const long LostMessageId = 0;

    public long Id { get; set; }

    public long CookId { get; set; }

    public long MenuId { get; set; }

    public long GroupId { get; set; }

    public MenuPostStatus Status { get; set; } = MenuPostStatus.Pending;

    /// <summary>
    /// Telegram message id; set exactly when the post is <see cref="MenuPostStatus.Posted"/>. <see cref="LostMessageId"/>:
    /// the post is in the group, but nothing can edit it (<see cref="EditsStoppedAt"/> is set).
    /// </summary>
    public long? MessageId { get; set; }

    public DateTimeOffset? PostedAt { get; set; }

    /// <summary>The last sending error, for <see cref="MenuPostStatus.Failed"/>.</summary>
    public string? Error { get; set; }

    public DateTimeOffset? LastEditedAt { get; set; }

    /// <summary>Failed sends so far (transient errors); after the fifth the post is failed.</summary>
    public int Attempts { get; set; }

    /// <summary>When a pending post may be sent (again); null: at once.</summary>
    public DateTimeOffset? NextAttemptAt { get; set; }

    /// <summary>The text (caption) Telegram has now; the updater edits only when the new text differs.</summary>
    public string? LastText { get; set; }

    /// <summary>Sent as a photo with a caption (edited with editMessageCaption), or as a text message.</summary>
    public bool HasPhoto { get; set; }

    /// <summary>Set after a permanent edit refusal (message deleted, no rights), or without a message id: the updater no longer edits this post.</summary>
    public DateTimeOffset? EditsStoppedAt { get; set; }

    /// <summary>When the updater edited the post to "Qabul yopildi" (no button) after the menu closed.</summary>
    public DateTimeOffset? ClosedShownAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
