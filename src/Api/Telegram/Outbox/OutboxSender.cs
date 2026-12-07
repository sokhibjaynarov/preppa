using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Platform;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using Oshpazim.Infrastructure.Telegram.Bots;
using Telegram.Bot;
using Telegram.Bot.Types;

namespace Oshpazim.Api.Telegram.Outbox;

/// <summary>
/// Sends <c>outbox_messages</c> through <see cref="BotGateway"/>: at once when <see cref="OutboxSignal"/> fires,
/// otherwise every <see cref="PollInterval"/>. Messages to one chat go in order (a later one waits while an earlier
/// one is pending); different chats are sent in parallel, so one chat's rate limit never holds up the others. A
/// failure is retried with a growing delay (after a 429, never sooner than its <c>retry_after</c>); a 4xx other than 429 is final, as is running out of attempts. Each message is locked (<c>FOR UPDATE SKIP LOCKED</c>) while it is sent, so two senders never send
/// it twice.
/// </summary>
public sealed class OutboxSender(
    IServiceScopeFactory scopes,
    BotGateway gateway,
    OutboxSignal signal,
    TimeProvider time,
    ILogger<OutboxSender> logger) : BackgroundService
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    public const int MaxAttempts = 10;

    private const int BatchSize = 100;

    private const int ParallelChats = 16;

    private static readonly TimeSpan FirstRetry = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan MaxRetry = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await SendDueAsync(stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError("Outbox round failed: {ExceptionType}.", exception.GetType().Name);
            }

            try
            {
                await signal.WaitAsync(PollInterval, time, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>One round: every message that is due and first in its chat's line.</summary>
    public async Task SendDueAsync(CancellationToken cancellationToken)
    {
        List<OutboxKey> due;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
            var now = time.GetUtcNow();
            var pending = db.OutboxMessages.Where(message => message.SentAt == null && message.FailedAt == null);
            due = await pending
                .Where(message => message.NextAttemptAt <= now
                    && !pending.Any(earlier => earlier.BotId == message.BotId && earlier.ChatId == message.ChatId && earlier.Id < message.Id))
                .OrderBy(message => message.Id)
                .Select(message => new OutboxKey(message.Id, message.BotId, message.ChatId))
                .Take(BatchSize)
                .ToListAsync(cancellationToken);
        }

        // Only the first pending message of each chat is due, so each group is a single message; a group would still
        // keep its order.
        var chats = due.GroupBy(message => (message.BotId, message.ChatId)).ToList();
        await Parallel.ForEachAsync(
            chats,
            new ParallelOptions { MaxDegreeOfParallelism = ParallelChats, CancellationToken = cancellationToken },
            async (chat, ct) =>
            {
                foreach (var message in chat.OrderBy(message => message.Id))
                {
                    await SendOneAsync(message.Id, ct);
                }
            });
    }

    private async Task SendOneAsync(long id, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // outbox_messages has no cook_id: a platform table, no tenant clause to add.
        var message = await db.OutboxMessages
            .FromSql($"SELECT * FROM outbox_messages WHERE id = {id} AND sent_at IS NULL AND failed_at IS NULL FOR UPDATE SKIP LOCKED")
            .SingleOrDefaultAsync(cancellationToken);
        if (message is null)
        {
            return;
        }

        var cookId = await db.CookBots
            .IgnoreQueryFilters([TenantFilter.Name])
            .Where(bot => bot.BotId == message.BotId)
            .Select(bot => (long?)bot.CookId)
            .SingleOrDefaultAsync(cancellationToken);
        var target = new BotTarget(message.BotId, cookId);

        try
        {
            await CallAsync(target, message, cancellationToken);
            message.SentAt = time.GetUtcNow();
        }
        catch (BotCallFailedException exception) when (message.FallbackBotId is long && CannotReachTheCook(exception))
        {
            await MoveToFallbackAsync(scope.ServiceProvider, db, message, cookId, exception, cancellationToken);
        }
        catch (BotCallFailedException exception) when (message.FallbackBotId is long && RetriesUsedUp(message, exception))
        {
            // The cook's own bot kept failing (5xx, no answer, a 429 it would not wait out): the cook's message still
            // goes out, from the platform bot (SPEC "Oshpazga xabarlar qaysi botdan"). This says nothing about whether
            // the cook may be written to, so cook_chat_access stays as it is.
            await MoveToFallbackAsync(scope.ServiceProvider, db, message, cookId, exception, cancellationToken);
        }
        catch (BotCallFailedException exception)
        {
            message.Attempts++;
            message.LastError = string.Create(
                CultureInfo.InvariantCulture, $"{exception.ErrorCode?.ToString(CultureInfo.InvariantCulture) ?? "no answer"}: {exception.Description}");
            var final = exception.ErrorCode is >= 400 and < 500 and not 429;

            // A private chat (positive id) refused with 403: the customer blocked the cook's bot.
            if (exception.ErrorCode == 403 && message.ChatId > 0 && cookId is long blockedCookId)
            {
                await CustomerMessaging.SetAsync(db, blockedCookId, message.ChatId, canMessage: false, cancellationToken);
            }

            if (final || message.Attempts >= MaxAttempts)
            {
                message.FailedAt = time.GetUtcNow();
                await AlertOwnersAsync(scope.ServiceProvider, message, cancellationToken);
                logger.LogWarning(
                    "Outbox message {MessageId} ({Method}) of bot {BotId} to chat {ChatId} failed for good after {Attempts} attempts.",
                    message.Id, message.Method, message.BotId, message.ChatId, message.Attempts);
            }
            else
            {
                // A 429 the gateway would not wait out (retry_after beyond its limit): not before Telegram allows it.
                var delay = RetryDelay(message.Attempts);
                if (exception.RetryAfter is TimeSpan retryAfter && retryAfter > delay)
                {
                    delay = retryAfter;
                }

                message.NextAttemptAt = time.GetUtcNow() + delay;
            }
        }
        catch (BotNotFoundException) when (message.FallbackBotId is long)
        {
            await MoveToFallbackAsync(scope.ServiceProvider, db, message, cookId, null, cancellationToken);
        }
        catch (BotNotFoundException)
        {
            message.Attempts++;
            message.FailedAt = time.GetUtcNow();
            message.LastError = "unknown bot";
            await AlertOwnersAsync(scope.ServiceProvider, message, cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        scope.ServiceProvider.GetRequiredService<AfterCommit>().Run();
    }

    /// <summary>
    /// A cook message the cook's own bot refused (403: the cook has not pressed Start, or blocked it; 400 "chat not
    /// found": never opened it; 401: its token is broken; or the bot is unknown) moves, as the same row, to its fallback (the platform bot) and is due at once: it
    /// is sent once and no owner alert is queued, its failure alert still holds for the platform attempt. A 403 or 400 turns
    /// <c>cook_chat_access</c> off, so later messages go to the platform bot directly; the daily hint follows. SPEC
    /// "Oshpazga xabarlar qaysi botdan".
    /// </summary>
    private async Task MoveToFallbackAsync(
        IServiceProvider services,
        OshpazimDbContext db,
        OutboxMessage message,
        long? cookId,
        BotCallFailedException? exception,
        CancellationToken cancellationToken)
    {
        var refusedBy = message.BotId;
        message.LastError = exception is null
            ? "unknown bot; moved to the platform bot"
            : string.Create(
                CultureInfo.InvariantCulture,
                $"{exception.ErrorCode?.ToString(CultureInfo.InvariantCulture) ?? "no answer"}: {exception.Description}; moved to the platform bot");
        var fallbackBotId = message.FallbackBotId!.Value;
        var chatId = message.ChatId;
        var now = time.GetUtcNow();
        message.BotId = fallbackBotId;
        message.FallbackBotId = null;
        message.Attempts = 0;
        message.NextAttemptAt = now;

        // The rest of this chat's line on the cook's bot (earlier parts of one summary, later messages) moves with it,
        // in the same transaction: left behind, they would be sent after what was queued for the platform bot in the
        // meantime (access is off now), or after the hint. Rows without a fallback (the cook's command menu, replies
        // to the cook as a customer) stay: the platform bot cannot carry them.
        await db.OutboxMessages
            .Where(other => other.BotId == refusedBy && other.ChatId == chatId && other.FallbackBotId != null
                && other.SentAt == null && other.FailedAt == null && other.Id != message.Id)
            .ExecuteUpdateAsync(set => set
                .SetProperty(other => other.BotId, fallbackBotId)
                .SetProperty(other => other.FallbackBotId, (long?)null)
                .SetProperty(other => other.Attempts, 0)
                .SetProperty(other => other.NextAttemptAt, now), cancellationToken);
        services.GetRequiredService<AfterCommit>().Add(signal.Notify);

        if (cookId is not long refusingCookId)
        {
            return;
        }

        var noChat = exception?.ErrorCode is 403 or 400;
        if (noChat)
        {
            await db.CookBots.IgnoreQueryFilters([TenantFilter.Name])
                .Where(bot => bot.BotId == refusedBy && bot.CookChatAccess)
                .ExecuteUpdateAsync(set => set.SetProperty(bot => bot.CookChatAccess, false).SetProperty(bot => bot.CookChatAccessAt, now), cancellationToken);
        }

        logger.LogInformation(
            "Outbox message {MessageId} of bot {BotId} refused ({Error}): moved to the platform bot.",
            message.Id, refusedBy, exception?.ErrorCode?.ToString(CultureInfo.InvariantCulture) ?? "unknown bot");
        var messenger = services.GetRequiredService<CookMessenger>();
        if (await messenger.ChatAsync(refusingCookId, cancellationToken) is { } chat && chat.TelegramUserId == message.ChatId)
        {
            await messenger.HintAsync(chat, noChat ? CookHint.Start : CookHint.Broken, cancellationToken);
        }
    }

    /// <summary>The attempt that just failed was the last one this message gets, and it would not be final anyway.</summary>
    private static bool RetriesUsedUp(OutboxMessage message, BotCallFailedException exception) =>
        message.Attempts + 1 >= MaxAttempts && exception.ErrorCode is not (>= 400 and < 500 and not 429);

    /// <summary>
    /// The cook's own bot cannot write to the cook: 403 (not started, blocked), 400 "chat not found" (the cook never
    /// opened it) or 401 (its token). Anything else is retried or fails on the cook's bot as before.
    /// </summary>
    private static bool CannotReachTheCook(BotCallFailedException exception) =>
        exception.ErrorCode is 403 or 401
        || (exception.ErrorCode == 400 && exception.Description?.Contains("chat not found", StringComparison.OrdinalIgnoreCase) == true);

    /// <summary>
    /// A message that carries an <see cref="OutboxFailureAlert"/> (the deadline summary) failed for good: the owners hear
    /// about its event once, in the same transaction that marks it failed; a later failing message of the same event
    /// adds nothing. Two failing at the very same moment collide on the unique <c>(alert_key, chat_id)</c>: the loser
    /// rolls back and is retried next round, when the alert is already there. The alert itself carries none, so this
    /// never loops.
    /// </summary>
    private static async Task AlertOwnersAsync(IServiceProvider services, OutboxMessage message, CancellationToken cancellationToken)
    {
        if (OutboxFailureAlert.Read(message.FailureAlert) is not { } alert)
        {
            return;
        }

        var values = alert.Values.Select(pair => (pair.Key, pair.Value)).Append(("error", message.LastError ?? "")).ToArray();
        await services.GetRequiredService<Platform.PlatformAlerts>().NotifyOwnersOnceAsync(alert.Event, alert.Key, cancellationToken, values);
    }

    private async Task CallAsync(BotTarget target, OutboxMessage message, CancellationToken cancellationToken)
    {
        switch (message.Method)
        {
            case BotOutbox.SendMessage:
                var payload = JsonNode.Parse(message.Payload!)!;
                var text = payload["text"]!.GetValue<string>();
                var markup = BotOutbox.ReadMarkup(payload);
                await gateway.CallAsync(
                    target,
                    message.ChatId,
                    message.Method,
                    (client, ct) => client.SendMessage(message.ChatId, text, replyMarkup: markup, cancellationToken: ct),
                    cancellationToken);
                break;

            case BotOutbox.SetChatCommands:
                var commands = BotOutbox.ReadCommands(JsonNode.Parse(message.Payload!)!);
                await gateway.CallAsync(
                    target,
                    message.ChatId,
                    message.Method,
                    (client, ct) => client.SetMyCommands(commands, new BotCommandScopeChat { ChatId = message.ChatId }, cancellationToken: ct),
                    cancellationToken);
                break;

            case BotOutbox.LeaveChat:
                await gateway.CallAsync(
                    target, message.ChatId, message.Method, (client, ct) => client.LeaveChat(message.ChatId, ct), cancellationToken);
                break;

            default:
                throw new InvalidOperationException($"Outbox method {message.Method} is not supported.");
        }
    }

    /// <summary>1 s, 2 s, 4 s … up to 5 minutes.</summary>
    private static TimeSpan RetryDelay(int attempts) =>
        TimeSpan.FromTicks(Math.Min(FirstRetry.Ticks << Math.Min(attempts - 1, 20), MaxRetry.Ticks));

    private sealed record OutboxKey(long Id, long BotId, long ChatId);
}
