using Preppa.Domain.Finance;
using Telegram.Bot.Types.ReplyMarkups;

namespace Preppa.Api.Billing.Online;

/// <summary>
/// The pay-with-app buttons under a "please pay" message (step 19c): one URL button per configured app, two a row, each
/// opening <c>{WebhookBaseUrl}/pay/{ref}/{app}</c>, which creates or reuses the invoice's WLCM order and redirects.
/// The button URL never changes, so an old message keeps working: /pay decides when it is opened.
/// </summary>
public sealed class InvoicePayLinks(OnlineBilling billing, InvoicePayRefs refs)
{
    private const int ButtonsPerRow = 2;

    public string Url(long invoiceId, InvoicePaymentMethod provider) =>
        $"{billing.PayBaseUrl}/{refs.Create(invoiceId)}/{OnlineProviders.Name(provider)}";

    /// <summary>The buttons of an invoice's message; null when apps are off for its cook (<see cref="OnlineBilling.IsEnabledFor"/>).</summary>
    public InlineKeyboardMarkup? Markup(Invoice invoice)
    {
        if (!billing.IsEnabledFor(invoice.CookId) || billing.Providers.Count == 0)
        {
            return null;
        }

        return new InlineKeyboardMarkup(billing.Providers
            .Select(provider => InlineKeyboardButton.WithUrl(OnlineProviders.Label(provider), Url(invoice.Id, provider)))
            .Chunk(ButtonsPerRow));
    }
}
