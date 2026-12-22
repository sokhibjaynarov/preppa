using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Preppa.Api.Telegram.Outbox;
using Preppa.Api.Telegram.Platform;
using Preppa.Domain.Analytics;
using Preppa.Domain.Cooks;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Telegram.Bots;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace Preppa.Api.Telegram.CookBots;

/// <summary>
/// Linking groups (SPEC "Guruhga ulash"): the <c>/start@bot g_&lt;token&gt;</c> that the cook's <c>startgroup</c> link
/// sends links the group to the token's cook (<see cref="LinkAsync"/>); <c>my_chat_member</c> keeps the bot's status
/// and, when it is removed, records <c>bot_removed_at</c> and alerts the cook and the owners. Platform code: no
/// tenant; runs in the webhook's transaction.
/// </summary>
public sealed class GroupMembershipHandler(
    PreppaDbContext db,
    FollowUpCalls followUps,
    BotOutbox outbox,
    GroupLinks groupLinks,
    PlatformAlerts alerts,
    CookMessenger cookMessenger,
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
            // Linking takes the cook's token (the /start@bot g_<token> that follows); a join alone only updates a
            // group that is already linked.
            if (group is { BotRemovedAt: null })
            {
                group.BotStatus = status;
                group.Title = title;
                await db.SaveChangesAsync(cancellationToken);
            }
            else
            {
                logger.LogInformation("Bot {BotId} joined chat {ChatId}: waiting for the group link token.", bot.BotId, update.Chat.Id);
            }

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
        await cookMessenger.NotifyAsync(bot.CookId, "cook.bot_removed", null, cancellationToken, ("group", group.Title));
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

    /// <summary>
    /// <c>/start@bot g_&lt;token&gt;</c> in a group (what <c>startgroup</c> sends): the group is linked to the token's cook,
    /// whoever added the bot. An unknown or revoked token, or another cook's, links nothing, and the bot leaves a group it
    /// was only just added to. Anyone in a group can write this, so in a linked group it changes nothing, and what is
    /// written to another bot is that bot's business.
    /// </summary>
    public async Task LinkAsync(WebhookBot bot, Message message, string payload, CancellationToken cancellationToken)
    {
        var chat = message.Chat;
        var self = await db.CookBots
            .IgnoreQueryFilters([TenantFilter.Name])
            .Where(row => row.BotId == bot.BotId)
            .Select(row => new { row.Id, row.Username })
            .SingleAsync(cancellationToken);
        var group = await db.TgGroups
            .IgnoreQueryFilters([TenantFilter.Name])
            .SingleOrDefaultAsync(row => row.CookBotId == self.Id && row.ChatId == chat.Id, cancellationToken);
        if (await groupLinks.CookOfAsync(payload, cancellationToken) != bot.CookId)
        {
            var isForAnotherBot = PlatformUpdateHandler.AddressedBot(message.Text) is { } name
                && !name.Equals(self.Username, StringComparison.OrdinalIgnoreCase);
            if (isForAnotherBot || group is { BotRemovedAt: null })
            {
                logger.LogInformation("Bot {BotId}: a group link token in chat {ChatId} ignored: not this cook's.", bot.BotId, chat.Id);
                return;
            }

            logger.LogWarning("Bot {BotId}: chat {ChatId} sent an unknown, revoked or foreign group link token: leaving.", bot.BotId, chat.Id);
            outbox.Leave(bot.BotId, chat.Id);
            return;
        }

        var title = chat.Title ?? "";
        if (group is { BotRemovedAt: null })
        {
            group.Title = title;
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        var now = time.GetUtcNow();
        if (group is null)
        {
            // Posts go out in the cook's language until the cook picks the group's own (SPEC "Menyu posti").
            // A cook with no owner (made in the admin panel, or released) posts in Uzbek.
            var language = await (
                    from cook in db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
                    join owner in db.Users.IgnoreQueryFilters([TenantFilter.Name]) on cook.OwnerUserId equals owner.Id into owners
                    from owner in owners.DefaultIfEmpty()
                    where cook.Id == bot.CookId
                    select owner == null ? Cook.LanguageWithoutOwner : owner.Language)
                .SingleAsync(cancellationToken);
            group = new TgGroup
            {
                Language = language,
                CookId = bot.CookId,
                CookBotId = self.Id,
                ChatId = chat.Id,
                Title = title,
                BotStatus = GroupBotStatus.Member,
            };
            db.TgGroups.Add(group);
        }
        else if (group.BotStatus is GroupBotStatus.Left or GroupBotStatus.Kicked)
        {
            group.BotStatus = GroupBotStatus.Member;
        }

        group.Title = title;
        group.BotRemovedAt = null;
        group.LinkedAt = now;
        AddEvent(bot.CookId, EventType.GroupLinked, chat.Id, now);
        await db.SaveChangesAsync(cancellationToken);

        followUps.CountMembers(bot.Target, group.Id, chat.Id);
        logger.LogInformation("Bot {BotId} linked to chat {ChatId}.", bot.BotId, chat.Id);
        await cookMessenger.NotifyAsync(bot.CookId, "cook.group_linked", null, cancellationToken, ("group", title));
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
