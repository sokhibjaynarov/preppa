namespace Oshpazim.Domain.Cooks;

/// <summary>
/// A "Botimni yaratish" link given to one person (table <c>bot_creation_requests</c>). A managed bot is linked to the
/// cook only when its creator is <see cref="CreatorTelegramId"/> of a request that has not expired or been used:
/// the suggested username alone proves nothing, anyone can create a bot under it.
/// </summary>
public sealed class BotCreationRequest : ICookOwned
{
    public long Id { get; set; }

    public long CookId { get; set; }

    /// <summary>Telegram user the link was given to: the cook, or an owner who creates bots for cooks.</summary>
    public long CreatorTelegramId { get; set; }

    /// <summary>The username in the link; decides between several cooks the same creator holds requests for.</summary>
    public required string SuggestedUsername { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? UsedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
