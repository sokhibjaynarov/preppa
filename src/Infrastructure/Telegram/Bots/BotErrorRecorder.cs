using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Oshpazim.Domain.Platform;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Infrastructure.Telegram.Bots;

/// <summary>Platform code: each error is written in its own scope with no tenant.</summary>
public sealed class BotErrorRecorder(IServiceScopeFactory scopes, TimeProvider time, ILogger<BotErrorRecorder> logger)
    : IBotErrorRecorder
{
    private const int MaxDescriptionLength = 500;

    public async Task RecordAsync(BotTarget bot, long? chatId, string method, int? errorCode, string? description)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
            db.BotErrors.Add(new BotError
            {
                CookId = bot.CookId,
                BotId = bot.BotId,
                ChatId = chatId,
                Method = method,
                ErrorCode = errorCode,
                Description = description is { Length: > MaxDescriptionLength } ? description[..MaxDescriptionLength] : description,
                CreatedAt = time.GetUtcNow(),
            });
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            logger.LogError(
                "Could not record the failed {Method} call of bot {BotId}: {ExceptionType}.",
                method,
                bot.BotId,
                exception.GetType().Name);
        }
    }
}
