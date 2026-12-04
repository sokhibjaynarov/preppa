namespace Oshpazim.Domain.Cooks;

/// <summary>
/// An office linked to a Telegram group: the group's menu post shows the bonus progress of its linked offices only,
/// so one company never sees another company's name or order count.
/// </summary>
public sealed class GroupOffice : ICookOwned
{
    public long Id { get; set; }

    public long CookId { get; set; }

    public long GroupId { get; set; }

    public long OfficeId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
