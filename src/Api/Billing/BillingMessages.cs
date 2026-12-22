using Preppa.Api.Billing.Online;
using Preppa.Api.Deadlines;
using Preppa.Api.Telegram;
using Preppa.Domain;
using Preppa.Domain.Finance;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Api.Billing;

/// <summary>
/// The billing texts of the platform bot (step 11; seeded in the <c>Billing</c> migration, uz and ru): the invoice with
/// what its amount is made of and the platform card, the owner's reminder, "to'lov qabul qilindi", "muddati o'tdi",
/// past_due. Money as "35 000" ("35,000" in English), dates <c>dd.MM.yyyy</c> in Tashkent, the period "01.11.2026 – 30.11.2026". Without a
/// platform card the support contact stands in its place. With payment apps on (step 19c) the "please pay" texts add
/// <c>bot.invoice.apps</c> after the card: the message then carries the apps' buttons (<see cref="InvoicePayLinks"/>).
/// </summary>
public sealed class BillingMessages(BotTexts texts, SupportContact support, PreppaDbContext db, OnlineBilling online)
{
    public static string Period(DateOnly start, DateOnly end) =>
        $"{CookNotifications.Date(start)} – {CookNotifications.Date(end.AddDays(-1))}";

    public static string Period(Invoice invoice) => Period(invoice.PeriodStart, invoice.PeriodEnd);

    public static string Due(DateTimeOffset dueAt) => CookNotifications.Date(TashkentTime.Today(dueAt));

    public static string Money(long amount, Language language) => DeadlineSummary.Format(amount, language);

    public async Task<string> IssuedAsync(Invoice invoice, Language language, CancellationToken cancellationToken)
    {
        var breakdown = await texts.GetAsync(
            "bot.invoice.breakdown", language, null, cancellationToken,
            ("monthly", Money(invoice.MonthlyPrice, language)),
            ("orders", invoice.OrderCount.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            ("per_order", Money(invoice.PerOrderPrice, language)));
        return await TextAsync("bot.invoice_issued", invoice, language, cancellationToken, ("breakdown", breakdown));
    }

    public Task<string> ReminderAsync(Invoice invoice, Language language, CancellationToken cancellationToken) =>
        TextAsync("bot.invoice_reminder", invoice, language, cancellationToken);

    public Task<string> OverdueAsync(Invoice invoice, Language language, CancellationToken cancellationToken) =>
        TextAsync("bot.invoice_overdue", invoice, language, cancellationToken);

    public Task<string> PastDueAsync(Invoice invoice, Language language, CancellationToken cancellationToken) =>
        TextAsync("bot.cook_past_due", invoice, language, cancellationToken);

    public Task<string> PaidAsync(Invoice invoice, Language language, CancellationToken cancellationToken) =>
        texts.GetAsync("bot.invoice_paid", language, null, cancellationToken, Values(invoice, language));

    /// <summary>The <c>{period}</c>, <c>{amount}</c>, <c>{due}</c> values of an invoice text.</summary>
    public static (string Name, string Value)[] Values(Invoice invoice, Language language) =>
        [("period", Period(invoice)), ("amount", Money(invoice.Amount, language)), ("due", Due(invoice.DueAt))];

    private async Task<string> TextAsync(
        string key, Invoice invoice, Language language, CancellationToken cancellationToken, params (string Name, string Value)[] more)
    {
        var card = BillingSettings.CardLine(await BillingSettings.PaymentDetailsJsonAsync(db, cancellationToken)) is { } line
            ? await texts.GetAsync("bot.invoice.card", language, null, cancellationToken, ("card", line))
            : await texts.GetAsync("bot.invoice.no_card", language, null, cancellationToken, ("support", await support.GetAsync(cancellationToken)));
        if (online.IsEnabledFor(invoice.CookId))
        {
            card += await texts.GetAsync("bot.invoice.apps", language, null, cancellationToken);
        }

        (string, string)[] values = [.. Values(invoice, language), ("card", card), .. more];
        return await texts.GetAsync(key, language, null, cancellationToken, values);
    }
}
