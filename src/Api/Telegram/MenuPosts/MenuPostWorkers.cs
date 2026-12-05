using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Menus;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using Oshpazim.Infrastructure.Telegram.Bots;
using Telegram.Bot;

namespace Oshpazim.Api.Telegram.MenuPosts;

public sealed class MenuPostOptions
{
    public const string SectionName = "MenuPosts";

    /// <summary>How often posted menu posts are checked for a changed text (SPEC: at most every 30 seconds).</summary>
    public TimeSpan UpdateInterval { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>An update cycle longer than this logs a warning; three such cycles in a row alert Sentry once.</summary>
    public TimeSpan SlowCycleWarning { get; set; } = TimeSpan.FromSeconds(20);
}

/// <summary>A menu was published, or a post was sent for retry.</summary>
public sealed class MenuPostSignal : WorkSignal;

/// <summary>A menu closed: its posts should say "Qabul yopildi" now, not at the next update round.</summary>
public sealed class MenuPostUpdateSignal : WorkSignal;

/// <summary>
/// PublishScheduledMenus (SPEC "Background job'lar"): every <see cref="PollInterval"/>, and at once on
/// <see cref="MenuPostSignal"/>, opens scheduled menus whose time has come and sends every due pending post. A
/// BackgroundService rather than Hangfire (step 7): a just-published menu should not wait a minute for its posts.
/// </summary>
public sealed class MenuPostPublisher(
    IServiceScopeFactory scopes, MenuPostSignal signal, TimeProvider time, ILogger<MenuPostPublisher> logger) : BackgroundService
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError("Menu post round failed: {ExceptionType}.", exception.GetType().Name);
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

    private async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        List<long> dueMenus;
        List<long> duePosts;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
            var now = time.GetUtcNow();
            dueMenus = await db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name])
                .Where(menu => menu.Status == MenuStatus.Scheduled && menu.PublishAt <= now)
                .OrderBy(menu => menu.PublishAt).Select(menu => menu.Id).Take(100)
                .ToListAsync(cancellationToken);
        }

        foreach (var menuId in dueMenus)
        {
            await InScopeAsync(sender => sender.OpenScheduledAsync(menuId, cancellationToken), "menu", menuId, cancellationToken);
        }

        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
            var now = time.GetUtcNow();
            duePosts = await db.MenuPosts.IgnoreQueryFilters([TenantFilter.Name])
                .Where(post => post.Status == MenuPostStatus.Pending && (post.NextAttemptAt == null || post.NextAttemptAt <= now))
                .Join(db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name]).Where(menu => menu.Status == MenuStatus.Open),
                    post => post.MenuId, menu => menu.Id, (post, _) => post.Id)
                .OrderBy(id => id).Take(100)
                .ToListAsync(cancellationToken);
        }

        foreach (var postId in duePosts)
        {
            await InScopeAsync(sender => sender.SendAsync(postId, cancellationToken), "post", postId, cancellationToken);
        }
    }

    /// <summary>One scope per menu or post: one failure never leaks into, or stops, the next.</summary>
    private async Task InScopeAsync(Func<MenuPostSender, Task> work, string what, long id, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await work(scope.ServiceProvider.GetRequiredService<MenuPostSender>());
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError("Menu post work on {What} {Id} failed: {ExceptionType}.", what, id, exception.GetType().Name);
        }
    }
}

/// <summary>
/// UpdateMenuPosts (SPEC "Background job'lar"): every <see cref="MenuPostOptions.UpdateInterval"/> (30 s), re-renders
/// each posted post of an open menu and edits it only when the text changed (<c>menu_posts.last_text</c>):
/// <c>editMessageCaption</c> for a photo post, <c>editMessageText</c> for a text post. A closed menu's post is edited
/// once more, at once on <see cref="MenuPostUpdateSignal"/>: "Qabul yopildi" and no button (<c>closed_shown_at</c>).
/// </summary>
public sealed class MenuPostUpdater(
    IServiceScopeFactory scopes,
    IOptions<MenuPostOptions> options,
    MenuPostUpdateSignal signal,
    TimeProvider time,
    ISlowCycleAlert slowAlert,
    ILogger<MenuPostUpdater> logger) : BackgroundService
{
    private readonly SlowCycleMonitor slowCycles = new(options.Value.SlowCycleWarning);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await signal.WaitAsync(options.Value.UpdateInterval, time, stoppingToken);
                var started = time.GetTimestamp();
                var posts = 0;
                try
                {
                    posts = await RunOnceAsync(stoppingToken);
                }
                catch (Exception) when (!stoppingToken.IsCancellationRequested)
                {
                    // A failed cycle still took this long: it counts towards "slow" (the caller logs the error).
                    ReportCycle(posts, time.GetElapsedTime(started));
                    throw;
                }

                ReportCycle(posts, time.GetElapsedTime(started));
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                logger.LogError("Menu post update round failed: {ExceptionType}.", exception.GetType().Name);
            }
        }
    }

    /// <summary>Numbers only: a cycle with posts is Information, an empty one Debug (about 2880 a day), a slow one Warning.</summary>
    private void ReportCycle(int posts, TimeSpan elapsed)
    {
        var elapsedMs = (long)elapsed.TotalMilliseconds;
        if (slowCycles.IsSlow(elapsed))
        {
            logger.LogWarning("Menu post update cycle was slow: {Posts} posts, {ElapsedMs} ms (limit {ThresholdMs} ms).",
                posts, elapsedMs, (long)slowCycles.Threshold.TotalMilliseconds);
        }
        else if (posts > 0)
        {
            logger.LogInformation("Menu post update cycle: {Posts} posts, {ElapsedMs} ms.", posts, elapsedMs);
        }
        else
        {
            logger.LogDebug("Menu post update cycle: {Posts} posts, {ElapsedMs} ms.", posts, elapsedMs);
        }

        if (slowCycles.Record(elapsed))
        {
            slowAlert.Raise(posts, elapsed, slowCycles.Threshold, slowCycles.ConsecutiveLimit);
        }
    }

    private async Task<int> RunOnceAsync(CancellationToken cancellationToken)
    {
        List<long> posted;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
            var now = time.GetUtcNow();
            posted = await db.MenuPosts.IgnoreQueryFilters([TenantFilter.Name])
                .Where(post => post.Status == MenuPostStatus.Posted && post.EditsStoppedAt == null)
                .Join(db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name]),
                    post => post.MenuId, menu => menu.Id, (post, menu) => new { post, menu })
                .Where(row => (row.menu.Status == MenuStatus.Open && row.menu.DeadlineAt > now)
                    || ((row.menu.Status == MenuStatus.Closed || row.menu.Status == MenuStatus.Delivered) && row.post.ClosedShownAt == null))
                .Select(row => row.post)
                .Join(db.TgGroups.IgnoreQueryFilters([TenantFilter.Name])
                        .Where(group => group.BotRemovedAt == null
                            && (group.BotStatus == GroupBotStatus.Member || group.BotStatus == GroupBotStatus.Administrator)),
                    post => post.GroupId, group => group.Id, (post, _) => post.Id)
                .ToListAsync(cancellationToken);
        }

        foreach (var postId in posted)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await UpdateAsync(scope.ServiceProvider, postId, cancellationToken);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning("Menu post {PostId} update failed: {ExceptionType}.", postId, exception.GetType().Name);
            }
        }

        return posted.Count;
    }

    private async Task UpdateAsync(IServiceProvider services, long postId, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<OshpazimDbContext>();
        var post = await db.MenuPosts.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking().SingleAsync(row => row.Id == postId, cancellationToken);
        var rendered = await services.GetRequiredService<MenuPostRenderer>().RenderAsync(
            post.MenuId, post.GroupId, cancellationToken, post.HasPhoto ? MenuPostRenderer.MaxCaption : MenuPostRenderer.MaxText);
        if (post.MessageId is not long messageId)
        {
            return;
        }

        if (rendered.Text == post.LastText)
        {
            if (rendered.Closed)
            {
                await MarkClosedShownAsync(db, post, cancellationToken);
            }

            return;
        }

        var group = await db.TgGroups.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking().SingleAsync(row => row.Id == post.GroupId, cancellationToken);
        if (group.BotRemovedAt is not null || group.BotStatus is not (GroupBotStatus.Member or GroupBotStatus.Administrator))
        {
            // The bot was removed after this round listed the post (the round edits posts one by one): leave the group alone.
            return;
        }

        var botId = await db.CookBots.IgnoreQueryFilters([TenantFilter.Name])
            .Where(bot => bot.Id == group.CookBotId).Select(bot => bot.BotId).SingleAsync(cancellationToken);
        var gateway = services.GetRequiredService<BotGateway>();
        var target = new BotTarget(botId, post.CookId);
        try
        {
            if (post.HasPhoto)
            {
                await gateway.CallAsync(target, group.ChatId, "editMessageCaption", (client, token) =>
                    client.EditMessageCaption(group.ChatId, (int)messageId, rendered.Text, replyMarkup: rendered.Markup, cancellationToken: token), cancellationToken);
            }
            else
            {
                await gateway.CallAsync(target, group.ChatId, "editMessageText", (client, token) =>
                    client.EditMessageText(group.ChatId, (int)messageId, rendered.Text, replyMarkup: rendered.Markup, cancellationToken: token), cancellationToken);
            }
        }
        catch (BotCallFailedException error) when (error.Description?.Contains("message is not modified", StringComparison.OrdinalIgnoreCase) == true)
        {
            // Telegram already shows this text.
        }
        catch (BotCallFailedException error) when (error.ErrorCode is 400 or 403 or 404)
        {
            // Deleted message, no rights, gone chat: editing again every round only fills bot_errors.
            await db.MenuPosts.IgnoreQueryFilters([TenantFilter.Name])
                .Where(row => row.Id == post.Id && row.CookId == post.CookId)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(row => row.EditsStoppedAt, time.GetUtcNow())
                    .SetProperty(row => row.Error, $"edit {error.ErrorCode}: {error.Description}"), cancellationToken);
            logger.LogWarning("Menu post {PostId}: edits stopped after {ErrorCode}.", post.Id, error.ErrorCode);
            return;
        }

        await db.MenuPosts.IgnoreQueryFilters([TenantFilter.Name])
            .Where(row => row.Id == post.Id && row.CookId == post.CookId)
            .ExecuteUpdateAsync(set => set
                .SetProperty(row => row.LastText, rendered.Text)
                .SetProperty(row => row.LastEditedAt, time.GetUtcNow())
                .SetProperty(row => row.ClosedShownAt, row => rendered.Closed ? time.GetUtcNow() : row.ClosedShownAt), cancellationToken);
    }

    private Task MarkClosedShownAsync(OshpazimDbContext db, MenuPost post, CancellationToken cancellationToken) =>
        db.MenuPosts.IgnoreQueryFilters([TenantFilter.Name])
            .Where(row => row.Id == post.Id && row.CookId == post.CookId)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.ClosedShownAt, time.GetUtcNow()), cancellationToken);
}
