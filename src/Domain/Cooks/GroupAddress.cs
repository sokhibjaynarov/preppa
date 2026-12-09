namespace Oshpazim.Domain.Cooks;

/// <summary>
/// An address linked to a Telegram group: customers who come from the group choose among its linked addresses only,
/// so one company never sees another company's address.
/// </summary>
public sealed class GroupAddress : ICookOwned
{
    public long Id { get; set; }

    public long CookId { get; set; }

    public long GroupId { get; set; }

    public long AddressId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
