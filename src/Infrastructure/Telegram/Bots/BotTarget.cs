namespace Oshpazim.Infrastructure.Telegram.Bots;

/// <summary>A bot a call is made as. <see cref="CookId"/> is null for the platform bot.</summary>
public sealed record BotTarget(long BotId, long? CookId);
