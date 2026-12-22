using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Auth;
using Preppa.Api.Deadlines;
using Preppa.Api.Telegram;
using Preppa.Api.Telegram.MenuPosts;
using Preppa.Domain.Menus;
using Preppa.Infrastructure.Images;
using Preppa.Infrastructure.Menus;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Api.Cooks;

/// <summary>When a menu stops taking orders: closed now, or 15 minutes later; and the summary the cook works from then.</summary>
internal static class CookMenuDeadline
{
    /// <summary>
    /// "Qabulni hozir yopish": the deadline becomes now, so the server stops accepting orders at once. The UPDATE waits
    /// for orders in flight (they hold the menu FOR SHARE). Closing the day (ledger, summary) is step 7.
    /// </summary>
    /// <summary>
    /// "Qabulni hozir yopish": the deadline becomes now and the menu closes in this request, exactly as the deadline
    /// job closes it (<see cref="MenuCloser"/>), so the summary comes at once.
    /// </summary>
    public static async Task<Results<Ok<MenuResponse>, NotFound, ProblemHttpResult>> CloseNowAsync(
        long id, PreppaDbContext db, ImageUrls urls, MenuCloser closer, CookNotifications notifications, AfterCommit afterCommit,
        MenuPostUpdateSignal postSignal, CancellationToken cancellationToken)
    {
        var (result, _) = await closer.CloseNowAsync(
            id, (closed, ct) => notifications.SummaryAsync(closed.MenuId, closed.CookId, ct), cancellationToken);
        switch (result)
        {
            case CloseNowResult.NotFound:
                return TypedResults.NotFound();
            case CloseNowResult.NotOpen:
                return CookProblems.Conflict("not_open", "The menu is not taking orders.");
        }

        afterCommit.Run();
        postSignal.Notify();
        return TypedResults.Ok((await CookMenuView.LoadAsync(db, id, urls, cancellationToken))!);
    }

    public static readonly TimeSpan DeadlineExtension = TimeSpan.FromMinutes(15);

    /// <summary>
    /// "+15 daqiqa" on the "Bugun" screen (SPEC "Qoidalar", step 7): only while the menu is open and its deadline has
    /// not passed. The menu is locked FOR UPDATE, so the deadline job cannot close it in between.
    /// </summary>
    public static async Task<Results<Ok<MenuResponse>, NotFound, ProblemHttpResult>> ExtendDeadlineAsync(
        long id, ClaimsPrincipal user, PreppaDbContext db, ImageUrls urls, TimeProvider time, CancellationToken cancellationToken)
    {
        var cookId = user.GetCookId();
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            await db.Database.ExecuteSqlAsync(
                $"SELECT 1 FROM daily_menus WHERE id = {id} AND cook_id = {cookId} FOR UPDATE", cancellationToken);
            var menu = await db.DailyMenus.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
            if (menu is null)
            {
                return TypedResults.NotFound();
            }

            if (menu.Status != MenuStatus.Open || menu.DeadlineAt <= time.GetUtcNow())
            {
                return CookProblems.Conflict("not_open", "The menu is not taking orders.");
            }

            menu.DeadlineAt += DeadlineExtension;
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        return TypedResults.Ok((await CookMenuView.LoadAsync(db, id, urls, cancellationToken))!);
    }

    /// <summary>The three lists of the deadline summary (final after the close, else the current state).</summary>
    public static async Task<Results<Ok<MenuSummaryResponse>, NotFound>> SummaryAsync(
        long id, ClaimsPrincipal user, PreppaDbContext db, DeadlineSummary summary, CookViewer viewer, CancellationToken cancellationToken)
    {
        if (!await db.DailyMenus.AnyAsync(menu => menu.Id == id, cancellationToken))
        {
            return TypedResults.NotFound();
        }

        return TypedResults.Ok(MenuSummaryResponse.From(await summary.LoadAsync(id, user.GetCookId(), cancellationToken), viewer));
    }
}
