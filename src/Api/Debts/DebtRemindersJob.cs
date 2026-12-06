using Hangfire;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Telegram;
using Oshpazim.Api.Telegram.Outbox;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Finance;
using Oshpazim.Infrastructure.Orders;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Api.Debts;

/// <summary>
/// DebtReminders (SPEC "Background job'lar", step 10), Friday 16:00 Tashkent (<see cref="DebtReminderSchedule.Cron"/>):
/// for each cook who turned "Haftalik qarz eslatmasi" on, every customer with a debt who may be messaged and has not
/// turned it off in their Mini App profile (step 15, <c>debt_reminders_enabled</c>) gets one reminder from the cook's
/// bot. The message is queued in the transaction that inserts the week's <c>debt_notices</c> row, so a second (or
/// parallel) run sends nothing more. A late run after 20:00 sends nothing
/// (<see cref="DebtReminderSchedule.InWindow"/>); with no active bot nothing is claimed, so the reminder can go out
/// once the bot is back, still the same window. One customer's failure never stops the others; logs carry ids only.
/// </summary>
public sealed class DebtRemindersJob(IServiceScopeFactory scopes, TimeProvider time, ILogger<DebtRemindersJob> logger)
{
    public const string Id = "debt-reminders";

    [AutomaticRetry(Attempts = 0)]
    public async Task RunAsync(CancellationToken cancellationToken) => await RunOnceAsync([], cancellationToken);

    /// <param name="onlyCookIds">Only these cooks (tests share one database); empty: every cook.</param>
    public async Task RunOnceAsync(IReadOnlyCollection<long> onlyCookIds, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        if (!DebtReminderSchedule.InWindow(now))
        {
            logger.LogInformation("DebtReminders ran outside the Friday window; nothing sent.");
            return;
        }

        var cookIds = onlyCookIds.ToList();
        List<long> cooks;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
            var bots = db.CookBots.IgnoreQueryFilters([TenantFilter.Name]);
            cooks = await db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
                .Where(cook => cook.DebtRemindersEnabled
                    && bots.Any(bot => bot.CookId == cook.Id && bot.Status == CookBotStatus.Active)
                    && (cookIds.Count == 0 || cookIds.Contains(cook.Id)))
                .OrderBy(cook => cook.Id)
                .Select(cook => cook.Id)
                .ToListAsync(cancellationToken);
        }

        var week = DebtReminderSchedule.WeekKey(now);
        foreach (var cookId in cooks)
        {
            try
            {
                await RemindCookAsync(cookId, week, cancellationToken);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogError(exception, "DebtReminders for cook {CookId} failed.", cookId);
            }
        }
    }

    private async Task RemindCookAsync(long cookId, string week, CancellationToken cancellationToken)
    {
        List<long> customerIds;
        await using (var scope = scopes.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<CookTenant>().SetCook(cookId);
            var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
            var debtors = (await CustomerDebt.ComputeManyAsync(db, cancellationToken))
                .Where(pair => pair.Value.Total > 0).Select(pair => pair.Key).ToList();
            customerIds = await db.CookCustomers.AsNoTracking()
                .Where(customer => debtors.Contains(customer.Id) && customer.CanMessage && customer.DebtRemindersEnabled
                    && customer.User.TelegramUserId != null && customer.User.DeletedAt == null)
                .OrderBy(customer => customer.Id)
                .Select(customer => customer.Id)
                .ToListAsync(cancellationToken);
        }

        var sent = 0;
        foreach (var customerId in customerIds)
        {
            try
            {
                if (await RemindCustomerAsync(cookId, customerId, week, cancellationToken))
                {
                    sent++;
                }
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogError(exception, "DebtReminder for customer {CookCustomerId} of cook {CookId} failed.", customerId, cookId);
            }
        }

        logger.LogInformation("DebtReminders: cook {CookId}, {Sent} of {Debtors} customers reminded.", cookId, sent, customerIds.Count);
    }

    private async Task<bool> RemindCustomerAsync(long cookId, long customerId, string week, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        services.GetRequiredService<CookTenant>().SetCook(cookId);
        var db = services.GetRequiredService<OshpazimDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var botId = await db.CookBots.AsNoTracking().Where(bot => bot.Status == CookBotStatus.Active)
            .Select(bot => (long?)bot.BotId).FirstOrDefaultAsync(cancellationToken);
        var customer = await db.CookCustomers.AsNoTracking()
            .Where(row => row.Id == customerId && row.CanMessage && row.DebtRemindersEnabled
                && row.User.TelegramUserId != null && row.User.DeletedAt == null)
            .Select(row => new { TelegramUserId = row.User.TelegramUserId!.Value, row.User.Language })
            .SingleOrDefaultAsync(cancellationToken);
        if (botId is not long cookBotId || customer is null)
        {
            return false; // nothing claimed: the bot may come back within the window
        }

        var debt = await CustomerDebt.ComputeAsync(db, customerId, exceptOrderId: null, cancellationToken);
        if (debt.Total <= 0
            || !await DebtMessages.ClaimAsync(db, cookId, customerId, DebtNoticeKind.Weekly, week, time.GetUtcNow(), cancellationToken))
        {
            return false;
        }

        var cook = await db.Cooks.AsNoTracking().Where(row => row.Id == cookId)
            .Select(row => new { row.DisplayName, row.PaymentDetails }).SingleAsync(cancellationToken);
        var text = await services.GetRequiredService<DebtMessages>()
            .ReminderAsync(cookId, cook.DisplayName, cook.PaymentDetails, debt.Total, customer.Language, cancellationToken);
        services.GetRequiredService<BotOutbox>().Send(cookBotId, customer.TelegramUserId, text);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        services.GetRequiredService<AfterCommit>().Run();
        return true;
    }
}
