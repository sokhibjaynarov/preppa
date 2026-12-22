using Preppa.Domain.Cooks;

namespace Preppa.Infrastructure.Telegram.Bots;

public static class CookBotQueries
{
    /// <summary>
    /// The bots cooks have now. A <see cref="CookBotStatus.Disabled"/> row is a dead bot the owner took off its cook
    /// ("Botni uzish"): the cook is without a bot, and the row waits for the next one, which takes its place (so the
    /// groups keep their row and their addresses).
    /// </summary>
    public static IQueryable<CookBot> Linked(this IQueryable<CookBot> bots) => bots.Where(bot => bot.Status != CookBotStatus.Disabled);
}
