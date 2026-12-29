using System.Globalization;
using Microsoft.Extensions.Options;
using Preppa.Infrastructure.Telegram;

namespace Preppa.Api.Telegram;

/// <summary>
/// URLs of the one Mini App for every bot (SPEC "Mini App"): <c>{MiniAppUrl}?b=&lt;botId&gt;</c>, plus <c>m</c>
/// (menu id), <c>g</c> (signed group ref, <see cref="GroupRefs"/>), <c>w</c> (a cart of the cook's site) or <c>p</c> (page) when a button opens a particular
/// screen.
/// </summary>
public sealed class MiniAppLinks(IOptions<TelegramOptions> options)
{
    /// <summary>False when <c>Telegram:MiniAppUrl</c> is empty: bots then get no Mini App buttons.</summary>
    public bool IsConfigured => !string.IsNullOrEmpty(options.Value.MiniAppUrl);

    public string For(long botId, long? menuId = null, string? page = null, string? groupRef = null, string? webCart = null)
    {
        var url = options.Value.MiniAppUrl + "?b=" + botId.ToString(CultureInfo.InvariantCulture);
        if (menuId is long menu)
        {
            url += "&m=" + menu.ToString(CultureInfo.InvariantCulture);
        }

        if (groupRef is not null)
        {
            url += "&g=" + Uri.EscapeDataString(groupRef);
        }

        if (webCart is not null)
        {
            url += "&w=" + Uri.EscapeDataString(webCart);
        }

        if (page is not null)
        {
            url += "&p=" + Uri.EscapeDataString(page);
        }

        return url;
    }

    /// <summary>The bot's webhook URL, or null when <c>Telegram:WebhookBaseUrl</c> is empty.</summary>
    public string? WebhookFor(long botId) =>
        string.IsNullOrEmpty(options.Value.WebhookBaseUrl)
            ? null
            : options.Value.WebhookBaseUrl.TrimEnd('/') + "/tg/" + botId.ToString(CultureInfo.InvariantCulture);
}
