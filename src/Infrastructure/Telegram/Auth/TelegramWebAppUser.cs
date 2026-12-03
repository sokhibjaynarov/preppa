namespace Oshpazim.Infrastructure.Telegram.Auth;

public sealed record TelegramWebAppUser(long Id, string FirstName, string? LastName, string? Username, string? LanguageCode);
