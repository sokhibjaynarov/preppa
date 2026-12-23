using Microsoft.EntityFrameworkCore;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Telegram.Bots;
using Telegram.Bot;

namespace Preppa.Api.Telegram;

/// <summary>
/// Bot API calls that are no part of an update's outcome: a pressed button's spinner, a linked group's member count. A
/// handler asks for them and the webhook makes them once its transaction has ended, so a slow Telegram never holds a
/// database connection. Best effort: a failure is already in <c>bot_errors</c>, and the update stays handled.
/// </summary>
public sealed class FollowUpCalls(PreppaDbContext db, BotGateway gateway, TimeProvider time, ILogger<FollowUpCalls> logger)
{
    /// <summary>For all of them together: a later answer to a button is refused by Telegram anyway.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private readonly List<Func<CancellationToken, Task>> _calls = [];

    /// <summary>Stops the pressed button's spinner.</summary>
    public void AnswerCallback(BotTarget bot, string callbackQueryId) => _calls.Add(cancellationToken => gateway.CallAsync(
        bot, null, "answerCallbackQuery", (client, ct) => client.AnswerCallbackQuery(callbackQueryId, cancellationToken: ct), cancellationToken));

    /// <summary>Asks how many people are in a linked group and keeps the answer on the group.</summary>
    public void CountMembers(BotTarget bot, long groupId, long chatId) => _calls.Add(async cancellationToken =>
    {
        var count = await gateway.CallAsync(
            bot, chatId, "getChatMemberCount", (client, ct) => client.GetChatMemberCount(chatId, ct), cancellationToken);
        await db.TgGroups
            .IgnoreQueryFilters([TenantFilter.Name])
            .Where(group => group.Id == groupId && group.CookId == bot.CookId)
            .ExecuteUpdateAsync(set => set.SetProperty(group => group.MemberCount, count), cancellationToken);
    });

    /// <summary>Makes the calls. The caller's transaction must have ended.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        if (_calls.Count == 0)
        {
            return;
        }

        using var patience = new CancellationTokenSource(Patience, time);
        using var limited = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, patience.Token);
        foreach (var call in _calls)
        {
            try
            {
                await call(limited.Token);
            }
            catch (BotCallFailedException)
            {
                // Already in bot_errors.
            }
            catch (Exception exception)
            {
                // The update is committed: an error here must not make Telegram send it again.
                logger.LogWarning("A follow-up Bot API call was given up: {ExceptionType}.", exception.GetType().Name);
            }
        }

        _calls.Clear();
    }
}
