using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Auth;
using Preppa.Api.Cooks;
using Preppa.Api.Customers;
using Preppa.Api.Telegram.MenuPosts;
using Preppa.Domain;
using Preppa.Domain.Cooks;
using Preppa.Infrastructure.Images;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Api.Store;

/// <summary>
/// A cook's public site (21-qadam, docs/superpowers/specs/2026-12-29-cook-site.md): the menus, the dishes and the delivery
/// terms, for anybody, without a sign-in. The order itself is placed in Telegram: the site only hands its cart over (<see cref="StoreCarts"/>).
/// </summary>
public static class StoreEndpoints
{
    /// <summary>Bytes: a cart of 50 lines is about 2 000.</summary>
    private const int MaxBody = 16 * 1024;

    public static IServiceCollection AddStore(this IServiceCollection services)
    {
        services.AddOptions<StoreOptions>()
            .BindConfiguration(StoreOptions.SectionName)
            .Validate(options => options.HasValidHostSuffix, StoreOptions.InvalidHostSuffixMessage)
            .Validate(options => options.CartsPerMinute > 0, "Store:CartsPerMinute must be above 0.")
            .ValidateOnStart();
        services.AddSingleton<StoreCache>();
        services.AddSingleton<StoreSites>();
        services.AddSingleton<StoreCartLimiter>();
        return services;
    }

    public static IEndpointRouteBuilder MapStoreEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/store").RequireStoreSite();
        group.MapGet("", HomeAsync);
        group.MapGet("menus/{id:long}", MenuAsync);
        group.MapGet("dishes", DishesAsync);
        group.MapPost("carts", SaveCartAsync).LimitByAddress(AddressLimit.StoreCarts).WithMetadata(new RequestSizeLimitAttribute(MaxBody));
        group.MapPost("events", CountAsync).LimitByAddress(AddressLimit.StoreEvents).WithMetadata(new RequestSizeLimitAttribute(MaxBody));
        endpoints.MapStorePage();
        return endpoints;
    }

    /// <summary>
    /// Endpoints of a cook's site: anonymous, limited by the visitor's address, and the site is the request's host's. A host
    /// without an open site is 404, whatever the reason; a suspended cook's is 503 <c>site_unavailable</c>, and so is a
    /// database too busy to answer.
    /// </summary>
    private static RouteGroupBuilder RequireStoreSite(this RouteGroupBuilder group)
    {
        group.AllowAnonymous().LimitByAddress(AddressLimit.Store);
        group.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            try
            {
                if (await http.RequestServices.GetRequiredService<StoreSites>().FindAsync(http.Request.Host, http.RequestAborted) is not { } site)
                {
                    return TypedResults.NotFound();
                }

                if (site.Paused)
                {
                    return Unavailable();
                }

                http.RequestServices.GetRequiredService<CookTenant>().SetVisitor(site.CookId);
                http.Features.Set(site);
                return await next(context);
            }
            catch (TimeoutException)
            {
                return Unavailable();
            }
        });
        return group;
    }

    private static ProblemHttpResult Unavailable() =>
        CookProblems.Problem(StatusCodes.Status503ServiceUnavailable, "site_unavailable", "The site is not available now.");

    private static StoreSite Site(HttpContext http) => http.Features.GetRequiredFeature<StoreSite>();

    private static async Task<Ok<StoreResponse>> HomeAsync(HttpContext http, StoreSites sites, CancellationToken cancellationToken) =>
        TypedResults.Ok(await ReadHomeAsync(sites, Site(http), cancellationToken));

    internal static Task<StoreResponse> ReadHomeAsync(StoreSites sites, StoreSite site, CancellationToken cancellationToken) =>
        sites.ReadAsync(site, "home", async (db, services, token) =>
        {
            var now = services.GetRequiredService<TimeProvider>().GetUtcNow();
            var row = await db.Cooks.AsNoTracking()
                .Join(db.CookSites, cook => cook.Id, site => site.CookId, (cook, site) => new
                {
                    cook.DisplayName, cook.PhotoKey, cook.District, site.About, site.Instagram, site.Accent,
                })
                .SingleAsync(token);
            var bot = await BotAsync(db, token);
            var days = await PublishedMenus.DaysAsync(db, now, token);
            return new StoreResponse(
                row.DisplayName,
                services.GetRequiredService<ImageUrls>().For(row.PhotoKey),
                row.About,
                row.District,
                row.Instagram is { } name ? InstagramName.Url(name) : null,
                row.Accent,
                bot?.Username,
                StoreDeliveryTerms.Of(await CustomerAddressView.TermsAsync(db, token)),
                TashkentTime.Today(now),
                [.. days.Select(menu =>
                {
                    var accepting = PublishedMenus.AcceptsOrders(menu, now);
                    var url = accepting && bot is not null
                        ? MenuPostRenderer.StartUrl(bot.Username, bot.HasMainWebApp, MenuPostRenderer.StartPayload(menu.Id))
                        : null;
                    return new StoreDay(menu.Id, menu.Date, menu.Status, menu.DeadlineAt, accepting, url);
                })]);
        }, cancellationToken);

    /// <summary>One of the days on the site; an earlier menu is 404, so its ids do not tell a stranger how the cook sold.</summary>
    private static async Task<Results<Ok<StoreMenuResponse>, NotFound>> MenuAsync(
        long id, HttpContext http, StoreSites sites, CancellationToken cancellationToken)
    {
        var menu = await sites.ReadAsync(Site(http), $"menu {id}", async (db, services, token) =>
        {
            var now = services.GetRequiredService<TimeProvider>().GetUtcNow();
            return (await PublishedMenus.DaysAsync(db, now, token)).Any(day => day.Id == id)
                && await PublishedMenus.LoadAsync(db, id, services.GetRequiredService<ImageUrls>(), now, token) is { } found
                    ? StoreMenuResponse.Of(found)
                    : null;
        }, cancellationToken);
        return menu is null ? TypedResults.NotFound() : TypedResults.Ok(menu);
    }

    private static async Task<Ok<List<StoreDish>>> DishesAsync(HttpContext http, StoreSites sites, CancellationToken cancellationToken) =>
        TypedResults.Ok(await ReadDishesAsync(sites, Site(http), cancellationToken));

    internal static Task<List<StoreDish>> ReadDishesAsync(StoreSites sites, StoreSite site, CancellationToken cancellationToken) =>
        sites.ReadAsync(
            site,
            "dishes",
            async (db, services, token) =>
                (await PublishedMenus.DishesAsync(db, services.GetRequiredService<ImageUrls>(), token)).Select(StoreDish.Of).ToList(),
            cancellationToken);

    /// <summary>
    /// Saves the visitor's cart and answers the link that takes it to Telegram. Which of its rows can still be had, the Mini App
    /// asks the menu when it opens: here only the day is checked.
    /// </summary>
    private static async Task<Results<Ok<StoreCartResponse>, NotFound, ProblemHttpResult>> SaveCartAsync(
        StoreCartRequest request, HttpContext http, StoreSites sites, StoreCartLimiter limiter, TimeProvider time, CancellationToken cancellationToken)
    {
        var site = Site(http);
        if (request.ClientRequestId == Guid.Empty || request.Lines is not { } lines || !WebCart.AreValid(lines))
        {
            return CookProblems.BadRequest("invalid_request", $"1–{WebCart.MaxLines} different rows of the menu, 1–{WebCart.MaxQty} of each.");
        }

        if ((await ReadHomeAsync(sites, site, cancellationToken)).Days.Find(row => row.Id == request.MenuId) is not { } day)
        {
            return TypedResults.NotFound();
        }

        var now = time.GetUtcNow();
        if (day.OrderUrl is null || now >= day.DeadlineAt || await ReadBotAsync(sites, site, cancellationToken) is not { } bot)
        {
            return CookProblems.Conflict("menu_not_open", "The menu is not taking orders.");
        }

        if (!limiter.TryTake(site.CookId))
        {
            return RateLimits.TooManyRequests();
        }

        var token = await sites.WriteAsync(
            site, (db, timeout) => StoreCarts.SaveAsync(db, site.CookId, day.Id, lines, request.ClientRequestId, now, timeout));
        return TypedResults.Ok(new StoreCartResponse(MenuPostRenderer.StartUrl(bot.Username, bot.HasMainWebApp, StoreCarts.PayloadPrefix + token)));
    }

    private static Task<StoreBot?> ReadBotAsync(StoreSites sites, StoreSite site, CancellationToken cancellationToken) =>
        sites.ReadAsync(site, "bot", (db, _, token) => BotAsync(db, token), cancellationToken);

    private static Task<StoreBot?> BotAsync(PreppaDbContext db, CancellationToken cancellationToken) =>
        db.CookBots.Where(row => row.Status == CookBotStatus.Active)
            .Select(row => new StoreBot(row.Username, row.HasMainWebApp)).FirstOrDefaultAsync(cancellationToken);

    private static async Task<NoContent> CountAsync(StoreEventRequest request, HttpContext http, StoreSites sites, TimeProvider time)
    {
        var site = Site(http);
        await sites.WriteAsync(site, async (db, timeout) =>
        {
            await StoreCarts.CountAsync(db, site.CookId, time.GetUtcNow(), request.Kind == StoreEventKind.Visit ? StoreCount.Visit : StoreCount.Cart, timeout);
            return true;
        });
        return TypedResults.NoContent();
    }

    private sealed record StoreBot(string Username, bool? HasMainWebApp);
}
