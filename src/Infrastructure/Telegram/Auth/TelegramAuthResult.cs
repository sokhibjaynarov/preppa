namespace Oshpazim.Infrastructure.Telegram.Auth;

public sealed record TelegramAuthResult<T>(T? Value, TelegramAuthFailure? Failure)
{
    public bool IsValid => Failure is null;

    internal static TelegramAuthResult<T> Ok(T value) => new(value, null);

    internal static TelegramAuthResult<T> Fail(TelegramAuthFailure failure) => new(default, failure);
}
