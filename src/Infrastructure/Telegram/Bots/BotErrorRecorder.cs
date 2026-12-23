using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Preppa.Domain.Platform;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Infrastructure.Telegram.Bots;

/// <summary>
/// Platform code: each error is written in its own scope with no tenant. A burst of failures (Telegram refusing every
/// call) waits here in line for <see cref="MaxConnections"/> connections instead of taking the API's whole pool.
/// </summary>
public sealed class BotErrorRecorder(IServiceScopeFactory scopes, TimeProvider time, ILogger<BotErrorRecorder> logger)
    : IBotErrorRecorder, IDisposable
{
    private const int MaxDescriptionLength = 500;

    private const int MaxConnections = 2;

    private readonly SemaphoreSlim _line = new(MaxConnections);

    public void Dispose() => _line.Dispose();

    public async Task RecordAsync(BotTarget bot, long? chatId, string method, int? errorCode, string? description)
    {
        await _line.WaitAsync(CancellationToken.None);
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();

            // A private chat is named only while its person is somebody we know: the call may have been on its way when they
            // had their data erased.
            var isNobodys = chatId > 0
                && !await db.Users.IgnoreQueryFilters([TenantFilter.Name]).AnyAsync(user => user.TelegramUserId == chatId, CancellationToken.None);
            db.BotErrors.Add(new BotError
            {
                CookId = bot.CookId,
                BotId = bot.BotId,
                ChatId = isNobodys ? null : chatId,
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
        finally
        {
            _line.Release();
        }
    }
}
