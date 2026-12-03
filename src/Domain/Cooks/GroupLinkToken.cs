namespace Oshpazim.Domain.Cooks;

/// <summary>
/// The token in a cook's <c>t.me/&lt;bot&gt;?startgroup=g_&lt;token&gt;</c> link (table <c>group_link_tokens</c>).
/// Whoever adds the bot through the link, the group goes to the token's cook. One token serves any number of groups
/// until the cook revokes it.
/// </summary>
public sealed class GroupLinkToken : ICookOwned
{
    public long Id { get; set; }

    public long CookId { get; set; }

    public required string Token { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
