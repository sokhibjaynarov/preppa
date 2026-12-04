using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Telegram;
using Oshpazim.Api.Telegram.MenuPosts;
using Oshpazim.Domain.Menus;
using Oshpazim.Infrastructure.Menus;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Deadlines;

/// <summary>
/// Between the deadline and the next CloseDeadlines run (up to a minute) a menu is still "open" although no order is
/// taken. When the cook adds a phone order or cancels an order in that window, the menu is closed first, by the same
/// close as the job (bonus, ledger, summary), and the cook's action then runs as an after-close one (late order without
/// bonus, cancel with a ledger adjustment). Customers are not affected: their orders are refused after the deadline.
/// </summary>
public sealed class DueMenus(
    OshpazimDbContext db,
    MenuCloser closer,
    CookNotifications notifications,
    AfterCommit afterCommit,
    MenuPostUpdateSignal postSignal,
    TimeProvider time)
{
    public async Task CloseIfDueAsync(long menuId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        if (!await db.DailyMenus.AnyAsync(
                menu => menu.Id == menuId && menu.Status == MenuStatus.Open && menu.DeadlineAt <= now, cancellationToken))
        {
            return;
        }

        if (await closer.CloseIfDueAsync(menuId, (closed, ct) => notifications.SummaryAsync(closed.MenuId, closed.CookId, ct), cancellationToken))
        {
            afterCommit.Run();
            postSignal.Notify();
        }
    }
}
