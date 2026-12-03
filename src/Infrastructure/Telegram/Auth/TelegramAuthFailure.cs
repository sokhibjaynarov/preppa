namespace Oshpazim.Infrastructure.Telegram.Auth;

public enum TelegramAuthFailure
{
    Malformed,
    MissingHash,
    BadHash,
    Expired,
    FromFuture,
    MissingUser,
}
