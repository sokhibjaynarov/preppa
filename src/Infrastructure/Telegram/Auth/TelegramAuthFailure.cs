namespace Preppa.Infrastructure.Telegram.Auth;

public enum TelegramAuthFailure
{
    Malformed,
    MissingHash,
    BadHash,
    MissingSignature,
    BadSignature,
    Expired,
    FromFuture,
    MissingUser,
}
