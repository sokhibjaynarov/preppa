using Oshpazim.Domain.Users;

namespace Oshpazim.Domain.Platform;

/// <summary>Bot message text. A null <see cref="CookId"/> is the shared default; a cook may override it.</summary>
public sealed class MessageTemplate
{
    public long Id { get; set; }

    public required string Key { get; set; }

    public Language Lang { get; set; }

    public required string Text { get; set; }

    public long? CookId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
