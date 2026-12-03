using System.Globalization;

namespace Oshpazim.Infrastructure.Telegram.Bots;

public sealed class BotNotFoundException(long botId)
    : Exception($"Bot {botId.ToString(CultureInfo.InvariantCulture)} is not a known cook bot.")
{
    public long BotId { get; } = botId;
}
