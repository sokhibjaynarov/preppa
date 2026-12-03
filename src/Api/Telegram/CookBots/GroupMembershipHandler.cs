using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Oshpazim.Api.Telegram.Platform;
using Oshpazim.Domain.Analytics;
using Oshpazim.Domain.Cooks;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using Oshpazim.Infrastructure.Telegram.Bots;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace Oshpazim.Api.Telegram.CookBots;

/// <summary>
/// Linking groups (SPEC "Guruhga ulash"): <c>my_chat_member</c> links a group to the cook's bot when the cook (or an
/// admin) adds it, and records <c>bot_removed_at</c> and alerts the cook and the owners when it is removed.
/// Someone else adding the bot gets it to leave: the cook decides where their menu goes. Platform code: no tenant.
/// </summary>
public sealed class GroupMembershipHandler(
    OshpazimDbContext db,
    BotGateway gateway,
    PlatformAlerts alerts,
    TimeProvider time,
    ILogger<GroupMembershipHandler> logger)
{
    public async Task HandleAsync(WebhookBot bot, ChatMemberUpdated update, CancellationToken cancellationToken)
    {
        // Telegram always sends these; an update without them is not something to act on.
        if (update.Chat is null || update.From is null || update.NewChatMember is null)
        {
            logger.LogWarning("Bot {BotId} membership change ignored: incomplete update.", bot.BotId);
            return;
        }

        if (update.Chat.Type is not (ChatType.Group or ChatType.Supergroup))
        {
            logger.LogDebug("Bot {BotId} membership change ignored: chat type {ChatType}.", bot.BotId, update.Chat.Type);
            return;
        }

        var cookBotId = await db.CookBots
            .IgnoreQueryFilters([TenantFilter.Name])
            .Where(row => row.BotId == bot.BotId)
            .Select(row => row.Id)
            .SingleAsync(cancellationToken);
        var group = await db.TgGroups
            .IgnoreQueryFilters([TenantFilter.Name])
            .SingleOrDefaultAsync(row => row.CookBotId == cookBotId && row.ChatId == update.Chat.Id, cancellationToken);
        var status = Map(update.NewChatMember.Status);
        var title = update.Chat.Title ?? "";
        var now = time.GetUtcNow();

        if (update.NewChatMember.IsInChat)
        {
            if (group is { BotRemovedAt: null })
            {
                group.BotStatus = status;
                group.Title = title;
                await db.SaveChangesAsync(cancellationToken);
                return;
            }

            if (!await MayLinkAsync(bot.CookId, update.From.Id, cancellationToken))
            {
                logger.LogWarning(
                    "Bot {BotId} added to chat {ChatId} by {TelegramId}, who is not its cook: leaving.",
                    bot.BotId,
                    update.Chat.Id,
                    update.From.Id);
                await LeaveAsync(bot, update.Chat.Id, cancellationToken);
                return;
            }

            if (group is null)
            {
                group = new TgGroup { CookId = bot.CookId, CookBotId = cookBotId, ChatId = update.Chat.Id, Title = title };
                db.TgGroups.Add(group);
            }

            group.Title = title;
            group.BotStatus = status;
            group.BotRemovedAt = null;
            group.LinkedAt = now;
            group.MemberCount = await MemberCountAsync(bot, update.Chat.Id, cancellationToken) ?? group.MemberCount;
            AddEvent(bot.CookId, EventType.GroupLinked, update.Chat.Id, now);
            await db.SaveChangesAsync(cancellationToken);

            logger.LogInformation("Bot {BotId} linked to chat {ChatId}.", bot.BotId, update.Chat.Id);
            await alerts.NotifyCookAsync(bot.CookId, "cook.group_linked", null, cancellationToken, ("group", title));
            return;
        }

        if (group is null || group.BotRemovedAt is not null)
        {
            logger.LogDebug("Bot {BotId} left chat {ChatId}, which was not linked.", bot.BotId, update.Chat.Id);
            return;
        }

        group.BotStatus = status;
        group.BotRemovedAt = now;
        AddEvent(bot.CookId, EventType.GroupUnlinked, update.Chat.Id, now);
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Bot {BotId} removed from chat {ChatId}.", bot.BotId, update.Chat.Id);
        var cookName = await db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
            .Where(cook => cook.Id == bot.CookId).Select(cook => cook.DisplayName).SingleAsync(cancellationToken);
        await alerts.NotifyCookAsync(bot.CookId, "cook.bot_removed", null, cancellationToken, ("group", group.Title));
        await alerts.NotifyOwnersAsync("owner.bot_removed", null, cancellationToken, ("cook", cookName), ("group", group.Title));
    }

    /// <summary>A group that became a supergroup gets a new chat id (service message <c>migrate_to_chat_id</c>).</summary>
    public async Task MigrateAsync(WebhookBot bot, long oldChatId, long newChatId, CancellationToken cancellationToken)
    {
        try
        {
            var cookBots = db.CookBots.IgnoreQueryFilters([TenantFilter.Name]);
            var moved = await db.TgGroups
                .IgnoreQueryFilters([TenantFilter.Name])
                .Where(row => row.CookId == bot.CookId
                    && row.ChatId == oldChatId
                    && cookBots.Any(cookBot => cookBot.Id == row.CookBotId && cookBot.BotId == bot.BotId))
                .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.ChatId, newChatId), cancellationToken);
            logger.LogInformation(
                "Bot {BotId}: chat {OldChatId} became {NewChatId} ({Moved} groups moved).", bot.BotId, oldChatId, newChatId, moved);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            // The supergroup is already linked (its my_chat_member came first): keep that row.
            logger.LogInformation("Bot {BotId}: chat {NewChatId} is already linked; {OldChatId} kept.", bot.BotId, newChatId, oldChatId);
        }
    }

    /// <summary>The cook's owner or a platform admin may link a group.</summary>
    private async Task<bool> MayLinkAsync(long cookId, long telegramUserId, CancellationToken cancellationToken)
    {
        var users = db.Users.IgnoreQueryFilters([TenantFilter.Name]).Where(user => user.TelegramUserId == telegramUserId);
        return await db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
                .AnyAsync(cook => cook.Id == cookId && users.Any(user => user.Id == cook.OwnerUserId), cancellationToken)
            || await db.AdminUsers.AnyAsync(admin => users.Any(user => user.Id == admin.UserId), cancellationToken);
    }

    private async Task LeaveAsync(WebhookBot bot, long chatId, CancellationToken cancellationToken)
    {
        try
        {
            await gateway.CallAsync(bot.Target, chatId, "leaveChat", (client, ct) => client.LeaveChat(chatId, ct), cancellationToken);
        }
        catch (BotCallFailedException)
        {
            // Already in bot_errors; the group stays unlinked either way.
        }
    }

    private async Task<int?> MemberCountAsync(WebhookBot bot, long chatId, CancellationToken cancellationToken)
    {
        try
        {
            return await gateway.CallAsync(
                bot.Target, chatId, "getChatMemberCount", (client, ct) => client.GetChatMemberCount(chatId, ct), cancellationToken);
        }
        catch (BotCallFailedException)
        {
            return null;
        }
    }

    private void AddEvent(long cookId, EventType type, long chatId, DateTimeOffset now) =>
        db.Events.Add(new AnalyticsEvent
        {
            CookId = cookId,
            Type = type,
            Payload = JsonSerializer.Serialize(new { chat_id = chatId }),
            CreatedAt = now,
        });

    private static GroupBotStatus Map(ChatMemberStatus status) => status switch
    {
        ChatMemberStatus.Creator or ChatMemberStatus.Administrator => GroupBotStatus.Administrator,
        ChatMemberStatus.Member => GroupBotStatus.Member,
        ChatMemberStatus.Restricted => GroupBotStatus.Restricted,
        ChatMemberStatus.Kicked => GroupBotStatus.Kicked,
        _ => GroupBotStatus.Left,
    };
}
