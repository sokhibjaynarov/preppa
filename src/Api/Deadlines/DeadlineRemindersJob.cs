using Hangfire;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Telegram;
using Preppa.Api.Telegram.Outbox;
using Preppa.Domain.Cooks;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Users;
using Telegram.Bot.Types;
using Telegram.Bot.Types.ReplyMarkups;

namespace Preppa.Api.Deadlines;

/// <summary>
/// DeadlineReminders (SPEC "Background job'lar"), every minute: 30 minutes before an open menu's deadline the cook gets
/// the current state (platform bot); 15 minutes before, every customer of the cook who turned the reminder on
/// (<c>reminders_enabled</c>), may be messaged (<c>can_message</c>) and has no order on the menu yet gets a reminder
/// from the cook's bot with the menu button. Each kind is sent once per menu: the message is queued in the same
/// transaction that claims <c>cook_reminder_sent_at</c> / <c>customer_reminder_sent_at</c> with a conditional UPDATE, so
/// two runs at once send it once.
/// </summary>
public sealed class DeadlineRemindersJob(IServiceScopeFactory scopes, TimeProvider time, ILogger<DeadlineRemindersJob> logger)
{
    public const string Id = "deadline-reminders";

    public static readonly TimeSpan CookLead = TimeSpan.FromMinutes(30);

    public static readonly TimeSpan CustomerLead = TimeSpan.FromMinutes(15);

    [AutomaticRetry(Attempts = 0)]
    public async Task RunAsync(CancellationToken cancellationToken) => await RunOnceAsync([], cancellationToken);

    /// <param name="onlyCookIds">Only these cooks' menus (tests share one database); empty: every cook.</param>
    public async Task RunOnceAsync(IReadOnlyCollection<long> onlyCookIds, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var cookIds = onlyCookIds.ToList();
        List<(long MenuId, long CookId, bool Cook, bool Customers)> due;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
            var cookSoon = now + CookLead;
            var customerSoon = now + CustomerLead;
            due = (await db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
                    .Where(menu => menu.Status == MenuStatus.Open && menu.DeadlineAt > now
                        && ((menu.CookReminderSentAt == null && menu.DeadlineAt <= cookSoon)
                            || (menu.CustomerReminderSentAt == null && menu.DeadlineAt <= customerSoon))
                        && (cookIds.Count == 0 || cookIds.Contains(menu.CookId)))
                    .Select(menu => new
                    {
                        menu.Id,
                        menu.CookId,
                        Cook = menu.CookReminderSentAt == null && menu.DeadlineAt <= cookSoon,
                        Customers = menu.CustomerReminderSentAt == null && menu.DeadlineAt <= customerSoon,
                    })
                    .ToListAsync(cancellationToken))
                .Select(menu => (menu.Id, menu.CookId, menu.Cook, menu.Customers))
                .ToList();
        }

        foreach (var menu in due)
        {
            if (menu.Cook)
            {
                await InScopeAsync(menu.MenuId, "cook", (services, ct) => RemindCookAsync(services, menu.MenuId, menu.CookId, ct), cancellationToken);
            }

            if (menu.Customers)
            {
                await InScopeAsync(menu.MenuId, "customers", (services, ct) => RemindCustomersAsync(services, menu.MenuId, menu.CookId, ct), cancellationToken);
            }
        }
    }

    private async Task InScopeAsync(
        long menuId, string kind, Func<IServiceProvider, CancellationToken, Task<bool>> work, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var services = scope.ServiceProvider;
            var db = services.GetRequiredService<PreppaDbContext>();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            if (await work(services, cancellationToken))
            {
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                services.GetRequiredService<AfterCommit>().Run();
            }
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(exception, "Deadline reminder ({Kind}) for menu {MenuId} failed.", kind, menuId);
        }
    }

    private async Task<bool> RemindCookAsync(IServiceProvider services, long menuId, long cookId, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<PreppaDbContext>();
        var now = time.GetUtcNow();
        var claimed = await db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name])
            .Where(menu => menu.Id == menuId && menu.CookId == cookId && menu.CookReminderSentAt == null
                && menu.Status == MenuStatus.Open && menu.DeadlineAt > now)
            .ExecuteUpdateAsync(set => set.SetProperty(menu => menu.CookReminderSentAt, now), cancellationToken);
        if (claimed == 0)
        {
            return false;
        }

        await services.GetRequiredService<CookNotifications>().DeadlineSoonAsync(menuId, cookId, cancellationToken);
        return true;
    }

    private async Task<bool> RemindCustomersAsync(IServiceProvider services, long menuId, long cookId, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<PreppaDbContext>();
        var now = time.GetUtcNow();
        var claimed = await db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name])
            .Where(menu => menu.Id == menuId && menu.CookId == cookId && menu.CustomerReminderSentAt == null
                && menu.Status == MenuStatus.Open && menu.DeadlineAt > now)
            .ExecuteUpdateAsync(set => set.SetProperty(menu => menu.CustomerReminderSentAt, now), cancellationToken);
        if (claimed == 0)
        {
            return false;
        }

        var botId = await db.CookBots.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .Where(row => row.CookId == cookId && row.Status == CookBotStatus.Active)
            .Select(row => (long?)row.BotId)
            .FirstOrDefaultAsync(cancellationToken);
        if (botId is not long cookBotId)
        {
            return true; // no bot to write from: the reminder is spent all the same
        }

        var cookName = await db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
            .Where(cook => cook.Id == cookId).Select(cook => cook.DisplayName).SingleAsync(cancellationToken);

        var deadline = await db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name])
            .Where(menu => menu.Id == menuId).Select(menu => menu.DeadlineAt).SingleAsync(cancellationToken);
        await ForgottenCustomers.HoldRemindedAsync(db, cookId, cancellationToken);
        var orders = db.Orders.IgnoreQueryFilters([TenantFilter.Name]);
        var customers = await db.CookCustomers.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .Where(profile => profile.CookId == cookId && profile.RemindersEnabled && profile.CanMessage
                && profile.User.TelegramUserId != null && profile.User.DeletedAt == null
                && !orders.Any(order => order.MenuId == menuId && order.CookCustomerId == profile.Id && order.Status != OrderStatus.Cancelled))
            .Select(profile => new { TelegramUserId = profile.User.TelegramUserId!.Value, profile.User.Language })
            .ToListAsync(cancellationToken);

        var texts = services.GetRequiredService<BotTexts>();
        var links = services.GetRequiredService<MiniAppLinks>();
        var outbox = services.GetRequiredService<BotOutbox>();
        foreach (var customer in customers)
        {
            var text = await texts.GetAsync(
                "bot.deadline_reminder", customer.Language, cookId, cancellationToken,
                ("cook", cookName), ("time", CookNotifications.Time(deadline)));
            InlineKeyboardMarkup? markup = links.IsConfigured
                ? new InlineKeyboardMarkup(InlineKeyboardButton.WithWebApp(
                    await texts.GetAsync("bot.open_menu_button", customer.Language, cookId, cancellationToken),
                    new WebAppInfo(links.For(cookBotId, menuId))))
                : null;
            outbox.Send(cookBotId, customer.TelegramUserId, text, markup, expiresAt: deadline);
        }

        return true;
    }
}
