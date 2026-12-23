using System.Security.Claims;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Auth;
using Preppa.Api.Billing;
using Preppa.Api.Telegram;
using Preppa.Api.Telegram.MenuPosts;
using Preppa.Api.Telegram.Platform;
using Preppa.Domain.Analytics;
using Preppa.Domain.Cooks;
using Preppa.Domain.Menus;
using Preppa.Infrastructure.Images;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Api.Cooks;

/// <param name="PublishAt">Null or past: publish now (status open). Later: scheduled until then.</param>
public sealed record PublishMenuRequest(List<long>? GroupIds, DateTimeOffset? PublishAt);

/// <param name="GroupIds">More groups for a published menu; one that has its post already is skipped.</param>
public sealed record MenuGroupsRequest(List<long>? GroupIds);

/// <summary>
/// A menu goes out: a draft published now or at a set time, more groups for a published menu, a failed post sent again.
/// Nothing here calls Telegram: each leaves <c>pending</c> <c>menu_posts</c> rows and wakes the publisher after its commit.
/// </summary>
internal static class CookMenuPublishing
{
    public static readonly GroupBotStatus[] PostableGroups = [GroupBotStatus.Member, GroupBotStatus.Administrator];

    public static async Task<Results<Ok<MenuResponse>, NotFound, ProblemHttpResult>> PublishAsync(
        long id, PublishMenuRequest request, ClaimsPrincipal user, PreppaDbContext db, ImageUrls urls, TimeProvider time,
        MenuPostSignal postSignal, PlatformAlerts alerts, AfterCommit afterCommit, CancellationToken cancellationToken)
    {
        var cookId = user.GetCookId();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // The cook first (FOR SHARE): an owner's suspend in progress holds the cook FOR UPDATE, so the publish waits
        // and sees the new status. Then the menu: raw SQL bypasses the tenant filter, so it carries cook_id itself;
        // two publishes of one menu run one at a time.
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM cooks WHERE id = {cookId} FOR SHARE", cancellationToken);
        await db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM daily_menus WHERE id = {id} AND cook_id = {cookId} FOR UPDATE", cancellationToken);
        var menu = await db.DailyMenus.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (menu is null)
        {
            return TypedResults.NotFound();
        }

        if (menu.Status != MenuStatus.Draft)
        {
            return CookProblems.Conflict("menu_already_published", "The menu is already published.");
        }

        if (await CheckSuspendedAsync(db, cookId, cancellationToken) is { } suspended)
        {
            return suspended;
        }

        var now = time.GetUtcNow();
        if (menu.DeadlineAt <= now)
        {
            return CookProblems.Conflict("deadline_passed", "The order deadline has already passed.");
        }

        // Archived dishes, sets and bonuses still on the draft go now; a refusal below takes nothing off (no commit).
        if (await CookMenuRows.PrepareToPublishAsync(db, menu, cancellationToken) is { } notPublishable)
        {
            return notPublishable;
        }

        var groupIds = (request.GroupIds ?? []).Distinct().ToList();
        if (!await ArePostableAsync(db, groupIds, cancellationToken))
        {
            return InvalidGroups();
        }

        if (request.PublishAt is { } publishAt && publishAt > now)
        {
            if (CheckPublishTime(publishAt, menu.DeadlineAt) is { } tooLate)
            {
                return tooLate;
            }

            menu.Status = MenuStatus.Scheduled;
            menu.PublishAt = publishAt.ToUniversalTime(); // timestamptz takes UTC only; clients send +05:00
        }
        else
        {
            menu.Status = MenuStatus.Open;
            menu.PublishAt = now;
        }

        db.MenuPosts.AddRange(groupIds.Select(groupId => new MenuPost { CookId = cookId, MenuId = menu.Id, GroupId = groupId }));
        db.Events.Add(new AnalyticsEvent
        {
            CookId = cookId,
            UserId = user.GetUserId(),
            Type = EventType.MenuPublished,
            Payload = new JsonObject { ["menu_id"] = menu.Id, ["groups"] = groupIds.Count }.ToJsonString(),
        });
        await ChurnedCookAlert.QueueAsync(db, alerts, cookId, now, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        afterCommit.Run();
        postSignal.Notify(); // after the commit: the publisher finds the new pending posts at once
        return TypedResults.Ok((await CookMenuView.LoadAsync(db, menu.Id, urls, cancellationToken))!);
    }

    /// <summary>
    /// A published menu goes to more groups: a <c>pending</c> post for each chosen group that has none for this menu yet, so
    /// a repeat adds nothing. An open menu's post is sent at once, a scheduled one's when the menu opens. The same locks as
    /// a publish: the cook FOR SHARE (a suspend in progress, which drops a scheduled menu's posts, ends first), then the
    /// menu FOR UPDATE (a close, a scheduled opening and another request like this run wholly before or after).
    /// </summary>
    public static async Task<Results<Ok<MenuResponse>, NotFound, ProblemHttpResult>> AddGroupsAsync(
        long id, MenuGroupsRequest request, ClaimsPrincipal user, PreppaDbContext db, ImageUrls urls, TimeProvider time,
        MenuPostSignal postSignal, CancellationToken cancellationToken)
    {
        var cookId = user.GetCookId();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM cooks WHERE id = {cookId} FOR SHARE", cancellationToken);
            var menu = await CookMenuItemWrites.LockMenuAsync(db, id, cookId, cancellationToken);
            if (menu is null)
            {
                return TypedResults.NotFound();
            }

            if (await CheckSuspendedAsync(db, cookId, cancellationToken) is { } suspended)
            {
                return suspended;
            }

            if (menu.Status is not (MenuStatus.Open or MenuStatus.Scheduled) || menu.DeadlineAt <= time.GetUtcNow())
            {
                return CookProblems.Conflict("menu_closed", "Orders for this menu are closed.");
            }

            var groupIds = (request.GroupIds ?? []).Distinct().ToList();
            if (groupIds.Count == 0 || !await ArePostableAsync(db, groupIds, cancellationToken))
            {
                return InvalidGroups();
            }

            var posted = await db.MenuPosts.Where(post => post.MenuId == id).Select(post => post.GroupId).ToListAsync(cancellationToken);
            db.MenuPosts.AddRange(groupIds.Except(posted).Select(groupId => new MenuPost { CookId = cookId, MenuId = id, GroupId = groupId }));
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (Exception error) when (CookMenuItemWrites.IsLockTimeout(error))
        {
            return CookMenuItemWrites.MenuBusy();
        }

        postSignal.Notify(); // after the commit, as a publish
        return TypedResults.Ok((await CookMenuView.LoadAsync(db, id, urls, cancellationToken))!);
    }

    /// <summary>A suspended cook keeps the data but sends no menu to groups (SPEC "Oshpaz holatlari").</summary>
    private static async Task<ProblemHttpResult?> CheckSuspendedAsync(PreppaDbContext db, long cookId, CancellationToken cancellationToken) =>
        await db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).AnyAsync(
            cook => cook.Id == cookId && cook.Status == CookStatus.Suspended, cancellationToken)
            ? CookProblems.Conflict("cook_suspended", "The account is suspended: new menus cannot be published.")
            : null;

    /// <summary>Every one of the groups is the cook's and still has the bot.</summary>
    private static async Task<bool> ArePostableAsync(PreppaDbContext db, List<long> groupIds, CancellationToken cancellationToken) =>
        await db.TgGroups.CountAsync(group => groupIds.Contains(group.Id) && PostableGroups.Contains(group.BotStatus), cancellationToken) == groupIds.Count;

    private static ProblemHttpResult InvalidGroups() =>
        CookProblems.BadRequest("invalid_groups", "Every group must be linked and still have the bot.");

    /// <summary>
    /// "Qayta yuborish": a failed post of a menu still taking orders goes back to pending, its attempts reset
    /// (SPEC "Menyu posti"). Only failed posts: a posted one is never sent twice.
    /// </summary>
    public static async Task<Results<Ok<MenuResponse>, NotFound, ProblemHttpResult>> RetryPostAsync(
        long id, long groupId, PreppaDbContext db, ImageUrls urls, TimeProvider time, MenuPostSignal postSignal,
        CancellationToken cancellationToken)
    {
        var menu = await db.DailyMenus.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        var post = menu is null
            ? null
            : await db.MenuPosts.FirstOrDefaultAsync(row => row.MenuId == id && row.GroupId == groupId, cancellationToken);
        if (menu is null || post is null)
        {
            return TypedResults.NotFound();
        }

        if (post.Status != MenuPostStatus.Failed)
        {
            return CookProblems.Conflict("post_not_failed", "Only a failed post is sent again.");
        }

        if (menu.Status is not (MenuStatus.Open or MenuStatus.Scheduled) || menu.DeadlineAt <= time.GetUtcNow())
        {
            return CookProblems.Conflict("menu_closed", "Orders for this menu are closed.");
        }

        post.Status = MenuPostStatus.Pending;
        post.Attempts = 0;
        post.NextAttemptAt = null;
        post.Error = null;
        await db.SaveChangesAsync(cancellationToken);
        postSignal.Notify();
        return TypedResults.Ok((await CookMenuView.LoadAsync(db, menu.Id, urls, cancellationToken))!);
    }

    /// <summary>A scheduled menu opens while it still takes orders: checked when it is scheduled and when its times are edited.</summary>
    public static ProblemHttpResult? CheckPublishTime(DateTimeOffset publishAt, DateTimeOffset deadlineAt) =>
        publishAt >= deadlineAt ? CookProblems.BadRequest("publish_after_deadline", "Publish before the order deadline.") : null;
}
