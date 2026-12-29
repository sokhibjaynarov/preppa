using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.Extensions.Options;
using Preppa.Api.Auth;
using Preppa.Api.Deadlines;
using Preppa.Domain.Cooks;
using Preppa.Domain.Users;

namespace Preppa.Api.Store;

/// <summary>What the head of a page of a cook's site says: people see it as the link's preview in Telegram and Instagram.</summary>
/// <param name="Title">Of the browser's tab.</param>
/// <param name="Name">The link's title in a chat.</param>
internal sealed record StorePageHead(string SiteName, string Title, string Name, string Description, string? ImageUrl, string Url, SiteAccent Accent);

/// <summary>
/// The HTML of the cooks' sites (21-qadam, criteria 2, 3 and 7). Caddy sends every page of a site here as
/// <c>/store-page/…</c>. The server writes the head, because the programs that make a link's preview run no JavaScript; the
/// page itself is drawn by <c>/store.js</c> (web/miniapp/src/store), out of <c>/api/store</c>.
/// </summary>
public static class StorePage
{
    public const string Prefix = "/store-page";

    /// <summary>The visitor's cart: only their browser knows what is in it, so its head is the home page's.</summary>
    private const string CartPath = "/savat";

    private static readonly string[] Methods = ["GET", "HEAD"];

    public static void MapStorePage(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapMethods(Prefix + "/{**path}", Methods, PageAsync)
            .AllowAnonymous()
            .LimitByAddress(AddressLimit.Store)
            .ExcludeFromDescription();

    private static async Task<IResult> PageAsync(HttpContext http, StoreSites sites, IOptions<StoreOptions> options, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        var language = LanguageOf(http.Request);
        var path = http.Request.Path.Value![Prefix.Length..] is { Length: > 0 } rest ? rest : "/";
        try
        {
            if (await sites.FindAsync(http.Request.Host, cancellationToken) is not { } site)
            {
                // Not a permanent redirect: browsers keep those, and a cook may take an old name back.
                return await sites.MovedToAsync(http.Request.Host, cancellationToken) is { } moved
                    ? Results.Redirect(moved + new PathString(path).ToUriComponent() + http.Request.QueryString.ToUriComponent())
                    : Html(StorePageHtml.Missing(language), StatusCodes.Status404NotFound);
            }

            if (site.Paused)
            {
                return Html(StorePageHtml.Unavailable(language), StatusCodes.Status503ServiceUnavailable);
            }

            var store = await StoreEndpoints.ReadHomeAsync(sites, site, cancellationToken);
            var home = options.Value.UrlOf(site.Slug)!;
            if (path is "/" or CartPath)
            {
                return Html(StorePageHtml.Page(StorePageHtml.Home(store, home, language), language, found: true), StatusCodes.Status200OK);
            }

            var dish = DishIdOf(path) is { } id
                ? (await StoreEndpoints.ReadDishesAsync(sites, site, cancellationToken)).Find(row => row.Id == id)
                : null;
            return dish is null
                ? Html(StorePageHtml.Page(StorePageHtml.Home(store, home, language), language, found: false), StatusCodes.Status404NotFound)
                : Html(StorePageHtml.Page(StorePageHtml.Dish(store, dish, home, language), language, found: true), StatusCodes.Status200OK);
        }
        catch (TimeoutException)
        {
            return Html(StorePageHtml.Unavailable(language), StatusCodes.Status503ServiceUnavailable);
        }
    }

    /// <summary><c>/t/12</c>: a dish of the cook.</summary>
    private static long? DishIdOf(string path) =>
        path.StartsWith("/t/", StringComparison.Ordinal) && long.TryParse(path.AsSpan(3), NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;

    /// <summary>Russian for a browser that asks for it first, else Uzbek; the page's own switch comes later, in the browser.</summary>
    private static Language LanguageOf(HttpRequest request) =>
        request.GetTypedHeaders().AcceptLanguage.OrderByDescending(value => value.Quality ?? 1).FirstOrDefault()?.Value.StartsWith("ru", StringComparison.OrdinalIgnoreCase) == true
            ? Language.Ru
            : Language.Uz;

    private static IResult Html(string html, int statusCode) => Results.Content(html, "text/html; charset=utf-8", Encoding.UTF8, statusCode);
}

/// <summary>The texts and the markup. Texts live here, not in <c>message_templates</c>: they are a web page's, not a bot's.</summary>
internal static class StorePageHtml
{
    public static StorePageHead Home(StoreResponse store, string home, Language language) => new(
        store.Name,
        store.Name + (language == Language.Ru ? ": меню и цены" : ": menyu va narxlar"),
        store.Name,
        store.About ?? About(language),
        store.PhotoUrl,
        home + "/",
        store.Accent);

    public static StorePageHead Dish(StoreResponse store, StoreDish dish, string home, Language language)
    {
        var name = $"{dish.Name}, {DeadlineSummary.Format(dish.Price, language)} {(language == Language.Ru ? "сум" : "so'm")}";
        return new(
            store.Name, $"{name} | {store.Name}", name, dish.Description ?? store.About ?? About(language), dish.PhotoUrl ?? store.PhotoUrl,
            string.Create(CultureInfo.InvariantCulture, $"{home}/t/{dish.Id}"), store.Accent);
    }

    /// <summary>No such site, whatever the reason.</summary>
    public static string Missing(Language language) => language == Language.Ru
        ? Message(language, "Такого сайта нет", "Проверьте адрес или попросите у повара новую ссылку.")
        : Message(language, "Bunday sayt yo'q", "Manzilni tekshiring yoki oshpazdan yangi havolani so'rang.");

    public static string Unavailable(Language language) => language == Language.Ru
        ? Message(language, "Сайт временно не работает", "Зайдите чуть позже.")
        : Message(language, "Sayt vaqtincha ishlamayapti", "Birozdan keyin yana kiring.");

    /// <param name="found">False: a page the site does not have; the browser draws the way back.</param>
    public static string Page(StorePageHead head, Language language, bool found)
    {
        var image = head.ImageUrl is { } url
            ? $"""
              <meta property="og:image" content="{Text(url)}">
              <meta name="twitter:card" content="summary_large_image">
              """
            : """<meta name="twitter:card" content="summary">""";
        var links = found
            ? $"""
              <link rel="canonical" href="{Text(head.Url)}">
              <meta property="og:url" content="{Text(head.Url)}">
              """
            : """<meta name="robots" content="noindex">""";
        return Document(
            language,
            head.Accent,
            $"""
            <title>{Text(head.Title)}</title>
            <meta name="description" content="{Text(head.Description)}">
            <meta property="og:type" content="website">
            <meta property="og:site_name" content="{Text(head.SiteName)}">
            <meta property="og:title" content="{Text(head.Name)}">
            <meta property="og:description" content="{Text(head.Description)}">
            {image}
            {links}
            <script type="module" src="/store.js"></script>
            """,
            $"""<div id="root"><header class="store-head"><h1 class="store-name">{Text(head.SiteName)}</h1><p>{Text(head.Description)}</p></header></div>""");
    }

    private static string About(Language language) =>
        language == Language.Ru ? "Меню и цены на каждый день. Заказ в Telegram." : "Har kungi menyu va narxlar. Buyurtma Telegram'da.";

    private static string Message(Language language, string title, string text) => Document(
        language,
        accent: null,
        $"""
        <title>{Text(title)}</title>
        <meta name="robots" content="noindex">
        """,
        $"""<main class="store-message"><h1>{Text(title)}</h1><p>{Text(text)}</p></main>""");

    private static string Document(Language language, SiteAccent? accent, string head, string body) =>
        $"""
        <!doctype html>
        <html lang="{language.ToString().ToLowerInvariant()}"{(accent is { } color ? $" data-accent=\"{color.ToString().ToLowerInvariant()}\"" : "")}>
        <head>
        <meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1, viewport-fit=cover">
        <link rel="icon" href="data:,">
        <link rel="stylesheet" href="/store.css">
        {head}
        </head>
        <body>
        {body}
        </body>
        </html>
        """;

    /// <summary>What a cook wrote is text here, in an element and in a quoted attribute.</summary>
    private static string Text(string value) => WebUtility.HtmlEncode(value);
}
