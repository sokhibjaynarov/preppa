namespace Oshpazim.Domain.Menus;

public enum MenuPostStatus
{
    /// <summary>Created when the menu is published; PublishScheduledMenus has not sent it yet.</summary>
    Pending,

    Posted,

    Failed,
}
