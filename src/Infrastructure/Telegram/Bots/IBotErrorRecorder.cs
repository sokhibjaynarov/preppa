namespace Oshpazim.Infrastructure.Telegram.Bots;

/// <summary>Writes failed Bot API calls to <c>bot_errors</c>.</summary>
public interface IBotErrorRecorder
{
    /// <summary>Never throws: a failure to record is logged and swallowed.</summary>
    Task RecordAsync(BotTarget bot, long? chatId, string method, int? errorCode, string? description);
}
