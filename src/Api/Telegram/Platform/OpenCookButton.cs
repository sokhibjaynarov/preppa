using System.Globalization;
using Microsoft.Extensions.Options;
using Telegram.Bot.Types.ReplyMarkups;

namespace Preppa.Api.Telegram.Platform;

/// <summary>"Oshpazni ochish": the cook's admin page, when <c>Admin:PanelUrl</c> is set; otherwise no button.</summary>
public sealed class OpenCookButton(IOptions<Owner.AdminPanelOptions> panel, BotTexts texts)
{
    public MarkupFactory? For(long cookId)
    {
        if (panel.Value.PanelUrl is not { Length: > 0 } url)
        {
            return null;
        }

        var link = $"{url.TrimEnd('/')}/cooks/{cookId.ToString(CultureInfo.InvariantCulture)}";
        return async (lang, ct) => new InlineKeyboardMarkup(InlineKeyboardButton.WithUrl(
            await texts.GetAsync("owner.open_cook_button", lang, null, ct), link));
    }
}
