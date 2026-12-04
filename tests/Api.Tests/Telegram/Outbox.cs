using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Tests.Shared;

namespace Oshpazim.Api.Tests.Telegram;

/// <summary>
/// Bot messages leave through the outbox after the webhook commits. Tests wait until the outbox has nothing left
/// for a chat, then look at what the fake Bot API received.
/// </summary>
internal static class Outbox
{
    /// <summary>Waits until every outbox message to <paramref name="chatId"/> is sent or has failed for good.</summary>
    public static async Task DrainedAsync(IServiceProvider services, long chatId, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(20));
        while (true)
        {
            await using (var scope = services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
                if (!await db.OutboxMessages.AnyAsync(
                        message => message.ChatId == chatId && message.SentAt == null && message.FailedAt == null,
                        TestContext.Current.CancellationToken))
                {
                    return;
                }
            }

            if (DateTime.UtcNow > deadline)
            {
                await using var scope = services.CreateAsyncScope();
                var stuck = await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().OutboxMessages
                    .Where(message => message.ChatId == chatId && message.SentAt == null && message.FailedAt == null)
                    .Select(message => $"#{message.Id} bot {message.BotId} attempts {message.Attempts} next {message.NextAttemptAt:O} error {message.LastError}")
                    .ToListAsync(TestContext.Current.CancellationToken);
                var oldest = await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().OutboxMessages
                    .Where(message => message.SentAt == null && message.FailedAt == null)
                    .OrderBy(message => message.Id)
                    .Take(5)
                    .Select(message => $"#{message.Id} bot {message.BotId} chat {message.ChatId} {message.Method} attempts {message.Attempts} next {message.NextAttemptAt:O}")
                    .ToListAsync(TestContext.Current.CancellationToken);
                throw new TimeoutException(
                    $"The outbox still has messages for chat {chatId}: {string.Join("; ", stuck)}. Oldest pending: {string.Join("; ", oldest)}");
            }

            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>Every <c>sendMessage</c> the bot made to the chat, once the outbox is drained for it.</summary>
    public static async Task<IReadOnlyList<TelegramCall>> MessagesAsync(ApiFactory factory, long botId, long chatId)
    {
        await DrainedAsync(factory.Services, chatId);
        var chat = chatId.ToString(CultureInfo.InvariantCulture);
        return [.. factory.Telegram.CallsTo(botId, "sendMessage").Where(call => call.Field("chat_id") == chat)];
    }
}
